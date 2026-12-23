using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using DataVault.Core.Models;

namespace DataVault.Core.Recognition;

internal sealed record ValidationIssueDraft(
    RecognitionIssueSeverity Severity,
    RecognitionIssueScope Scope,
    string Code,
    string? FieldName,
    string? Value,
    string Message);

internal sealed class RecordValidationOutcome
{
    public RecognizedRecord? Record { get; init; }

    public string? DuplicateKey { get; init; }

    public List<ValidationIssueDraft> Issues { get; } = new();

    public bool HasErrors => Issues.Any(i => i.Severity == RecognitionIssueSeverity.Error);

    public bool IsAccepted => Record is not null && !HasErrors;
}

/// <summary>
/// Проверка одной распознанной записи по политике приёма: обязательные поля,
/// форматы ФД/ФПД/ФН/ККТ/ИНН, дата, суммы, тип операции и уверенность.
/// </summary>
internal static class RecognizedRecordValidator
{
    private static readonly Regex OperationPattern = new(
        @"^(приход|возврат[ ]?прихода?|расход|возврат[ ]?расхода?|income|expense|income[ ]?refund|expense[ ]?refund|[1-4])$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    private static readonly JsonSerializerOptions ExtraJsonOptions = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static RecordValidationOutcome Validate(
        RecognitionDraft draft,
        int fallbackRecordNumber,
        RecordAcceptancePolicy policy)
    {
        var outcome = new RecordValidationOutcome();
        var issues = outcome.Issues;
        var recordNumber = draft.RecordNumber > 0 ? draft.RecordNumber : fallbackRecordNumber;

        var fdText = Required(draft.DocumentNumber, "НомерФД", "номер ФД", issues);
        long? documentNumber = null;
        if (fdText is not null)
        {
            if (long.TryParse(fdText, NumberStyles.None, CultureInfo.InvariantCulture, out var fd) &&
                fd is >= 1 and <= 999_999_999)
            {
                documentNumber = fd;
            }
            else
            {
                AddError(issues, "FIELD_TYPE", "НомерФД", fdText,
                    "Номер ФД должен быть целым числом от 1 до 999 999 999.");
            }
        }

        var fiscalSign = Required(draft.FiscalSign, "ФПД", "фискальный признак (ФПД)", issues);
        if (fiscalSign is not null)
        {
            // В выгрузках ОФД ФП может быть числом без ведущих нулей — дополняем до 10 цифр.
            if (fiscalSign.Length is > 0 and < 10 && fiscalSign.All(ch => ch is >= '0' and <= '9'))
            {
                fiscalSign = fiscalSign.PadLeft(10, '0');
            }

            if (!IsDigits(fiscalSign, 10, 10))
            {
                AddError(issues, "FIELD_TYPE", "ФПД", fiscalSign, "ФПД должен состоять ровно из 10 цифр.");
            }
        }

        var fiscalDriveNumber = Required(draft.FiscalDriveNumber, "ФН", "номер фискального накопителя (ФН)", issues);
        if (fiscalDriveNumber is not null && !IsDigits(fiscalDriveNumber, 10, 16))
        {
            AddError(issues, "FIELD_TYPE", "ФН", fiscalDriveNumber, "ФН должен состоять из 10–16 цифр.");
        }

        string? kkt = null;
        if (policy.RequireKkt)
        {
            kkt = Required(draft.KktRegNumber, "ККТ", "регистрационный номер ККТ", issues);
        }
        else if (!string.IsNullOrWhiteSpace(draft.KktRegNumber))
        {
            kkt = draft.KktRegNumber.Trim();
        }

        if (kkt is not null && !IsDigits(kkt, 14, 16))
        {
            AddError(issues, "FIELD_TYPE", "ККТ", kkt, "Регистрационный номер ККТ должен состоять из 14–16 цифр.");
        }

        string? inn = null;
        if (policy.RequireInn)
        {
            inn = Required(draft.Inn, "ИНН", "ИНН пользователя", issues);
        }
        else if (!string.IsNullOrWhiteSpace(draft.Inn))
        {
            inn = draft.Inn.Trim();
        }

        if (inn is not null && !IsInn(inn))
        {
            AddError(issues, "FIELD_TYPE", "ИНН", inn, "ИНН должен состоять из 10 или 12 цифр.");
        }

        string? buyerName = null;
        if (policy.RequireBuyerName)
        {
            buyerName = Required(draft.BuyerName, "Наименование", "наименование покупателя", issues);
        }
        else if (!string.IsNullOrWhiteSpace(draft.BuyerName))
        {
            buyerName = draft.BuyerName.Trim();
        }

        if (buyerName is { Length: > 300 })
        {
            AddError(issues, "FIELD_LENGTH", "Наименование", buyerName,
                "Наименование покупателя длиннее 300 символов.");
        }

        var dateText = Required(draft.ReceiptDate, "ДатаРасчета", "дата и время расчёта", issues);
        DateTime? receiptDate = null;
        if (dateText is not null)
        {
            if (RecognitionValueParser.TryParseDate(dateText, out var parsedDate))
            {
                receiptDate = parsedDate;
            }
            else
            {
                AddError(issues, "FIELD_TYPE", "ДатаРасчета", dateText,
                    "Не удалось разобрать дату расчёта. Ожидается, например, 18.12.2026 10:25.");
            }
        }

        var operation = Required(draft.OperationType, "ТипОперации", "тип операции", issues);
        if (operation is not null)
        {
            try
            {
                if (!OperationPattern.IsMatch(operation))
                {
                    AddError(issues, "FIELD_PATTERN", "ТипОперации", operation,
                        "Недопустимый тип операции. Ожидается приход, расход, возврат прихода/расхода или код 1–4.");
                }
            }
            catch (RegexMatchTimeoutException)
            {
                AddError(issues, "FIELD_PATTERN", "ТипОперации", operation,
                    "Проверка типа операции превысила допустимое время.");
            }
        }

        var totalText = Required(draft.Total, "Сумма", "итоговая сумма расчёта", issues);
        decimal? total = null;
        if (totalText is not null)
        {
            if (!RecognitionValueParser.TryParseMoney(totalText, out var parsedTotal))
            {
                AddError(issues, "FIELD_TYPE", "Сумма", totalText, "Не удалось разобрать итоговую сумму.");
            }
            else if (parsedTotal < policy.MinimumTotal || parsedTotal > policy.MaximumTotal)
            {
                AddError(issues, "FIELD_RANGE", "Сумма", totalText,
                    $"Итоговая сумма должна быть от {policy.MinimumTotal:N2} до {policy.MaximumTotal:N2}.");
            }
            else
            {
                total = parsedTotal;
            }
        }

        var cash = ParseOptionalMoney(draft.Cash, "Наличными", policy, issues);
        var electronic = ParseOptionalMoney(draft.Electronic, "Безналичными", policy, issues);
        var vat = ParseOptionalMoney(draft.Vat, "НДС", policy, issues);

        if (cash is decimal cashValue && electronic is decimal electronicValue && total is decimal totalValue &&
            Math.Abs(cashValue + electronicValue - totalValue) > 0.02m)
        {
            AddWarning(issues, "SUM_MISMATCH", "Сумма",
                $"{cashValue:N2} + {electronicValue:N2}",
                "Сумма наличных и безналичных не совпадает с итогом расчёта.");
        }

        string? taxSystem = null;
        if (!string.IsNullOrWhiteSpace(draft.TaxSystem))
        {
            taxSystem = draft.TaxSystem.Trim();
            if (taxSystem.Length > 100)
            {
                AddError(issues, "FIELD_LENGTH", "СНО", taxSystem,
                    "Система налогообложения длиннее 100 символов.");
            }
        }

        var confidence = draft.Confidence ?? 1.0;
        if (double.IsNaN(confidence) || double.IsInfinity(confidence) || confidence is < 0 or > 1)
        {
            AddError(issues, "FIELD_RANGE", "Уверенность", confidence.ToString(CultureInfo.InvariantCulture),
                "Уверенность распознавания должна быть числом от 0 до 1.");
        }
        else if (confidence < policy.MinimumConfidence)
        {
            var message =
                $"Уверенность распознавания {RecognitionDisplay.Confidence(confidence)} ниже порога " +
                $"{RecognitionDisplay.Confidence(policy.MinimumConfidence)}.";
            if (policy.RejectLowConfidence)
            {
                AddError(issues, "LOW_CONFIDENCE", "Уверенность",
                    confidence.ToString("P0", RecognitionDisplay.Culture), message);
            }
            else
            {
                AddWarning(issues, "LOW_CONFIDENCE", "Уверенность",
                    confidence.ToString("P0", RecognitionDisplay.Culture), message);
            }
        }

        if (outcome.HasErrors)
        {
            return outcome;
        }

        var record = new RecognizedRecord
        {
            RecordNumber = recordNumber,
            DocumentNumber = documentNumber!.Value,
            FiscalSign = fiscalSign!,
            FiscalDriveNumber = fiscalDriveNumber!,
            KktRegNumber = kkt ?? string.Empty,
            Inn = inn ?? string.Empty,
            BuyerName = buyerName,
            ReceiptDate = receiptDate!.Value,
            OperationType = operation!,
            Total = total!.Value,
            Cash = cash,
            Electronic = electronic,
            Vat = vat,
            TaxSystem = taxSystem,
            Confidence = confidence,
            SourceFileName = Truncate(draft.SourceFileName, 260),
            RawPayload = Truncate(draft.RawPayload, policy.MaxRawPayloadLength),
            ExtraJson = SerializeExtras(draft.ExtraFields, policy.MaxExtraJsonLength),
            SavedAt = DateTime.Now
        };

        return new RecordValidationOutcome
        {
            Record = record,
            DuplicateKey = $"{record.FiscalDriveNumber}|{record.DocumentNumber}|{record.FiscalSign}"
        };
    }

    private static decimal? ParseOptionalMoney(
        string? text,
        string field,
        RecordAcceptancePolicy policy,
        List<ValidationIssueDraft> issues)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var value = text.Trim();
        if (!RecognitionValueParser.TryParseMoney(value, out var parsed))
        {
            AddError(issues, "FIELD_TYPE", field, value, $"Не удалось разобрать сумму поля «{field}».");
            return null;
        }

        if (parsed < 0 || parsed > policy.MaximumTotal)
        {
            AddError(issues, "FIELD_RANGE", field, value,
                $"Сумма поля «{field}» должна быть от 0 до {policy.MaximumTotal:N2}.");
            return null;
        }

        return parsed;
    }

    private static string? Required(
        string? value,
        string field,
        string label,
        List<ValidationIssueDraft> issues)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            AddError(issues, "FIELD_EMPTY", field, value, $"Не заполнено обязательное поле: {label}.");
            return null;
        }

        return value.Trim();
    }

    private static bool IsDigits(string value, int minLength, int maxLength) =>
        value.Length >= minLength &&
        value.Length <= maxLength &&
        value.All(c => c is >= '0' and <= '9');

    private static bool IsInn(string value) =>
        IsDigits(value, 10, 10) || IsDigits(value, 12, 12);

    private static string? SerializeExtras(Dictionary<string, string?>? extras, int maxLength)
    {
        if (extras is null || extras.Count == 0)
        {
            return null;
        }

        var limited = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var pair in extras.Take(50))
        {
            limited[pair.Key] = pair.Value is { Length: > 1000 } ? pair.Value[..1000] : pair.Value;
        }

        var json = JsonSerializer.Serialize(limited, ExtraJsonOptions);
        if (json.Length <= maxLength)
        {
            return json;
        }

        return JsonSerializer.Serialize(
            new Dictionary<string, string?>
            {
                ["_truncated"] = "true",
                ["_originalLength"] = json.Length.ToString(CultureInfo.InvariantCulture)
            },
            ExtraJsonOptions);
    }

    private static string? Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        return value.Length <= maxLength ? value : value[..maxLength];
    }

    private static void AddError(
        List<ValidationIssueDraft> issues,
        string code,
        string? field,
        string? value,
        string message) =>
        issues.Add(new ValidationIssueDraft(
            RecognitionIssueSeverity.Error,
            RecognitionIssueScope.Record,
            code,
            field,
            value,
            message));

    private static void AddWarning(
        List<ValidationIssueDraft> issues,
        string code,
        string? field,
        string? value,
        string message) =>
        issues.Add(new ValidationIssueDraft(
            RecognitionIssueSeverity.Warning,
            RecognitionIssueScope.Record,
            code,
            field,
            value,
            message));
}

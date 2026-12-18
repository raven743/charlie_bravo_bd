using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using CheckControl.Core.Models;

namespace CheckControl.Core.Import;

/// <summary>
/// Преобразование исходной записи в нормализованный <see cref="Receipt"/>
/// и набор <see cref="SourceRequisite"/>. Понимает разные имена полей (русские и английские).
/// </summary>
public static class ReceiptMapper
{
    private const int MaxRequisiteValueLength = 2000;

    private static readonly Dictionary<string, string[]> AliasTable = new()
    {
        ["FiscalDocumentNumber"] = new[]
        {
            "ФД", "НомерФД", "Номер документа", "НомерДокумента",
            "FiscalDocumentNumber", "FiscalDocument", "DocumentNumber", "FD"
        },
        ["FiscalSign"] = new[]
        {
            "ФПД", "Фискальный признак", "Фискальный признак документа",
            "FiscalSign", "FiscalSignDocument", "FPD"
        },
        ["FiscalDriveNumber"] = new[]
        {
            "ФН", "НомерФН", "Номер фискального накопителя", "Заводской номер ФН",
            "FiscalDriveNumber", "FiscalDrive", "FN"
        },
        ["RegistrationNumber"] = new[]
        {
            "ККТ", "РегНомер", "Рег. номер ККТ", "Регистрационный номер ККТ", "Номер ККТ", "РНМ",
            "RegistrationNumber", "KKT", "KktRegNumber", "KKTRegNumber"
        },
        ["TaxpayerInn"] = new[]
        {
            "ИНН", "ИНН пользователя", "ИНН налогоплательщика",
            "TaxpayerInn", "INN", "UserInn"
        },
        ["TaxpayerName"] = new[]
        {
            "Наименование", "Наименование пользователя", "Наименование организации", "Покупатель",
            "TaxpayerName", "Buyer", "Name", "Organization"
        },
        ["SettlementDate"] = new[]
        {
            "Дата", "Дата расчёта", "Дата расчета", "Дата и время расчёта", "ДатаВремяРасчета",
            "SettlementDate", "DateTime", "Date", "ReceiptDate"
        },
        ["OperationType"] = new[]
        {
            "Тип", "Тип операции", "Признак расчёта", "Тип расчёта",
            "Operation", "OperationType", "PaymentType"
        },
        ["TotalSum"] = new[]
        {
            "Сумма", "Сумма расчёта", "Сумма расчета", "Сумма документа", "Итог",
            "TotalSum", "Total", "Sum"
        },
        ["CashSum"] = new[]
        {
            "Наличными", "Сумма наличными", "Наличные",
            "CashSum", "Cash"
        },
        ["ElectronicSum"] = new[]
        {
            "Безналичными", "Сумма безналичными", "Безнал", "Электронными",
            "ElectronicSum", "Electronic"
        },
        ["VatSum"] = new[]
        {
            "НДС", "Сумма НДС", "НДС итог",
            "VatSum", "VAT"
        },
        ["TaxationSystem"] = new[]
        {
            "СНО", "Система налогообложения",
            "TaxationSystem", "TaxSystem"
        }
    };

    private static readonly Dictionary<string, string> AliasToCanonical = BuildAliasMap();

    private static readonly string[] DateFormats =
    {
        "dd.MM.yyyy HH:mm:ss", "dd.MM.yyyy HH:mm", "dd.MM.yyyy",
        "d.M.yyyy H:mm:ss", "d.M.yyyy H:mm", "d.M.yyyy",
        "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-ddTHH:mm:ss.fff", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm", "yyyy-MM-dd",
        "dd/MM/yyyy HH:mm:ss", "dd/MM/yyyy HH:mm", "dd/MM/yyyy",
        "MM/dd/yyyy HH:mm:ss", "MM/dd/yyyy"
    };

    /// <summary>
    /// Нормализация имени поля: нижний регистр, только буквы и цифры, «ё» → «е».
    /// </summary>
    public static string Normalize(string name)
    {
        var builder = new StringBuilder(name.Length);
        foreach (var ch in name.Trim().ToLowerInvariant())
        {
            if (ch == 'ё')
            {
                builder.Append('е');
            }
            else if (char.IsLetterOrDigit(ch))
            {
                builder.Append(ch);
            }
        }

        return builder.ToString();
    }

    /// <summary>
    /// Строит чек и исходные реквизиты. Возвращает null, если запись не прошла проверку
    /// (текст причины — в <paramref name="error"/>).
    /// </summary>
    public static Receipt? Map(ParsedRow row, string sourceFile, out string? error)
    {
        error = null;

        var lookup = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var field in row.Fields)
        {
            var key = Normalize(field.Name);
            if (key.Length > 0 && !lookup.ContainsKey(key))
            {
                lookup[key] = field.Value;
            }
        }

        if (lookup.Count == 0)
        {
            error = "строка не содержит распознаваемых реквизитов чека";
            return null;
        }

        var fdText = OnlyDigits(Get(lookup, "FiscalDocumentNumber"));
        if (fdText.Length == 0)
        {
            error = "не указан номер фискального документа (ФД) — обязательное поле";
            return null;
        }

        if (!long.TryParse(fdText, out var fiscalDocumentNumber) || fiscalDocumentNumber <= 0)
        {
            error = "некорректный номер фискального документа (ФД) — требуется целое число больше нуля";
            return null;
        }

        var dateText = Get(lookup, "SettlementDate");
        if (string.IsNullOrWhiteSpace(dateText))
        {
            error = "не указана дата расчёта — обязательное поле";
            return null;
        }

        if (!TryParseDate(dateText, out var settlementDate))
        {
            error = $"некорректная дата расчёта «{dateText}»";
            return null;
        }

        var totalText = Get(lookup, "TotalSum");
        if (string.IsNullOrWhiteSpace(totalText))
        {
            error = "не указана сумма чека — обязательное поле";
            return null;
        }

        if (!TryParseMoney(totalText, out var total))
        {
            error = $"некорректная сумма чека «{totalText}»";
            return null;
        }

        if (total <= 0)
        {
            error = "сумма чека должна быть больше нуля";
            return null;
        }

        var warnings = new List<string>();

        var fiscalSign = Get(lookup, "FiscalSign").Trim();
        if (fiscalSign.Length == 0)
        {
            warnings.Add("не указан ФПД");
        }
        else if (!IsDigits(fiscalSign, 10, 10))
        {
            warnings.Add("ФПД должен состоять из 10 цифр");
        }

        var fiscalDrive = Get(lookup, "FiscalDriveNumber").Trim();
        if (fiscalDrive.Length == 0)
        {
            warnings.Add("не указан ФН");
        }
        else if (!IsDigits(fiscalDrive, 10, 16))
        {
            warnings.Add("ФН должен состоять из 10–16 цифр");
        }

        var registrationNumber = Get(lookup, "RegistrationNumber").Trim();
        if (registrationNumber.Length == 0)
        {
            warnings.Add("не указан регистрационный номер ККТ");
        }
        else if (!IsDigits(registrationNumber, 14, 16))
        {
            warnings.Add("регистрационный номер ККТ должен состоять из 14–16 цифр");
        }

        var inn = Get(lookup, "TaxpayerInn").Trim();
        if (inn.Length == 0)
        {
            warnings.Add("не указан ИНН");
        }
        else if (!IsDigits(inn, 10, 12) || (inn.Length != 10 && inn.Length != 12))
        {
            warnings.Add("ИНН должен состоять из 10 или 12 цифр");
        }

        var cash = ParseOptionalMoney(lookup, "CashSum", "наличных", warnings);
        var electronic = ParseOptionalMoney(lookup, "ElectronicSum", "безналичных", warnings);
        var vat = ParseOptionalMoney(lookup, "VatSum", "НДС", warnings);

        if (cash == 0 && electronic == 0)
        {
            warnings.Add("не указаны суммы оплаты: наличные и безналичные равны нулю");
        }
        else if (Math.Abs(cash + electronic - total) > 0.01m)
        {
            warnings.Add($"наличные и безналичные ({cash + electronic:N2}) не совпадают с итогом ({total:N2})");
        }

        if (vat > total)
        {
            warnings.Add($"НДС ({vat:N2}) больше суммы чека ({total:N2})");
        }

        var now = DateTime.Now;
        if (settlementDate > now.AddDays(1))
        {
            warnings.Add("дата расчёта находится в будущем");
        }
        else if (settlementDate < new DateTime(2000, 1, 1))
        {
            warnings.Add("дата расчёта слишком ранняя");
        }

        var operation = ParseOperation(Get(lookup, "OperationType"), warnings);
        var taxpayerName = Get(lookup, "TaxpayerName").Trim();
        var taxationSystem = Get(lookup, "TaxationSystem").Trim();

        var receipt = new Receipt
        {
            FiscalDocumentNumber = fiscalDocumentNumber,
            FiscalSign = fiscalSign,
            FiscalDriveNumber = fiscalDrive,
            RegistrationNumber = registrationNumber,
            TaxpayerInn = inn,
            TaxpayerName = taxpayerName.Length > 0 ? taxpayerName : null,
            OperationType = operation,
            SettlementDate = settlementDate,
            TotalSum = total,
            CashSum = cash,
            ElectronicSum = electronic,
            VatSum = vat,
            TaxationSystem = taxationSystem.Length > 0 ? taxationSystem : null,
            ValidationStatus = warnings.Count > 0 ? ValidationStatus.Warning : ValidationStatus.Valid,
            ValidationMessage = warnings.Count > 0 ? string.Join("; ", warnings) : null,
            SourceRowNumber = row.SourceLine,
            RowHash = ComputeRowHash(row.Fields)
        };

        receipt.CheckUid = ComputeCheckUid(receipt);

        for (var i = 0; i < row.Fields.Count; i++)
        {
            var field = row.Fields[i];
            var canonical = ResolveCanonical(field.Name);
            var value = field.Value.Length > MaxRequisiteValueLength
                ? field.Value[..MaxRequisiteValueLength]
                : field.Value;

            receipt.Requisites.Add(new SourceRequisite
            {
                OrdinalPosition = i + 1,
                FieldName = field.Name,
                FieldValue = value,
                DataType = ResolveDataType(canonical, value),
                SourceFile = sourceFile,
                SourceLine = row.SourceLine,
                IsKey = canonical is "FiscalDocumentNumber" or "FiscalSign" or "FiscalDriveNumber"
                    or "RegistrationNumber" or "TaxpayerInn",
                Comment = canonical is null ? "не отображён в поля чека" : "→ " + canonical
            });
        }

        return receipt;
    }

    public static bool TryParseDate(string? text, out DateTime value)
    {
        value = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var trimmed = text.Trim();
        if (DateTime.TryParseExact(trimmed, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out value))
        {
            return true;
        }

        var ru = new CultureInfo("ru-RU");
        return DateTime.TryParse(trimmed, ru, DateTimeStyles.AllowWhiteSpaces, out value)
               || DateTime.TryParse(trimmed, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out value);
    }

    public static bool TryParseMoney(string? text, out decimal value)
    {
        value = 0m;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var s = text.Trim()
            .Replace('\u00A0', ' ')
            .Replace("\u2009", string.Empty)
            .Replace(" ", string.Empty)
            .Replace("₽", string.Empty)
            .Replace("руб.", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("руб", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("RUB", string.Empty, StringComparison.OrdinalIgnoreCase);

        if (s.Length == 0)
        {
            return false;
        }

        var lastComma = s.LastIndexOf(',');
        var lastDot = s.LastIndexOf('.');

        if (lastComma >= 0 && lastDot >= 0)
        {
            if (lastComma > lastDot)
            {
                s = s.Replace(".", string.Empty).Replace(',', '.');
            }
            else
            {
                s = s.Replace(",", string.Empty);
            }
        }
        else if (lastComma >= 0)
        {
            s = s.Count(c => c == ',') > 1
                ? s.Replace(",", string.Empty)
                : s.Replace(',', '.');
        }
        else if (lastDot >= 0 && s.Count(c => c == '.') > 1)
        {
            s = s.Replace(".", string.Empty);
        }

        return decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out value);
    }

    private static decimal ParseOptionalMoney(
        Dictionary<string, string> lookup,
        string canonical,
        string title,
        List<string> warnings)
    {
        var text = Get(lookup, canonical);
        if (string.IsNullOrWhiteSpace(text))
        {
            return 0m;
        }

        if (TryParseMoney(text, out var value))
        {
            if (value < 0)
            {
                warnings.Add($"сумма {title} отрицательная «{text}»");
            }

            return value;
        }

        warnings.Add($"некорректная сумма {title} «{text}»");
        return 0m;
    }

    private static OperationType ParseOperation(string raw, List<string> warnings)
    {
        var n = Normalize(raw);

        if (n.Length == 0)
        {
            warnings.Add("не указан тип операции — принят «Приход»");
            return OperationType.Income;
        }

        if (n is "1" or "приход" or "income" or "приходный")
        {
            return OperationType.Income;
        }

        if (n is "2" or "возвратприхода" or "возврат" or "incomerefund")
        {
            return OperationType.IncomeRefund;
        }

        if (n is "3" or "расход" or "expense")
        {
            return OperationType.Expense;
        }

        if (n is "4" or "возвратрасхода" or "expenserefund")
        {
            return OperationType.ExpenseRefund;
        }

        if (n.Contains("возврат") && n.Contains("приход"))
        {
            return OperationType.IncomeRefund;
        }

        if (n.Contains("возврат") && n.Contains("расход"))
        {
            return OperationType.ExpenseRefund;
        }

        if (n.Contains("возврат"))
        {
            return OperationType.IncomeRefund;
        }

        if (n.Contains("расход"))
        {
            return OperationType.Expense;
        }

        if (n.Contains("приход"))
        {
            return OperationType.Income;
        }

        warnings.Add($"нераспознанный тип операции «{raw}» — принят «Приход»");
        return OperationType.Income;
    }

    private static string Get(Dictionary<string, string> lookup, string canonical)
    {
        if (!AliasTable.TryGetValue(canonical, out var aliases))
        {
            return string.Empty;
        }

        foreach (var alias in aliases)
        {
            if (lookup.TryGetValue(Normalize(alias), out var value) && !string.IsNullOrWhiteSpace(value))
            {
                return value;
            }
        }

        return string.Empty;
    }

    private static string? ResolveCanonical(string fieldName)
    {
        return AliasToCanonical.TryGetValue(Normalize(fieldName), out var canonical) ? canonical : null;
    }

    private static string ResolveDataType(string? canonical, string value)
    {
        return canonical switch
        {
            "FiscalDocumentNumber" => "integer",
            "SettlementDate" => "date",
            "TotalSum" or "CashSum" or "ElectronicSum" or "VatSum" => "decimal",
            "FiscalSign" or "FiscalDriveNumber" or "RegistrationNumber" or "TaxpayerInn" => "string",
            _ => InferDataType(value)
        };
    }

    private static string InferDataType(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "string";
        }

        var trimmed = value.Trim();

        if (TryParseDate(trimmed, out _))
        {
            return "date";
        }

        if (long.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
        {
            return "integer";
        }

        if (TryParseMoney(trimmed, out _))
        {
            return "decimal";
        }

        return "string";
    }

    /// <summary>
    /// Уникальный идентификатор чека: SHA-256 по ключевым реквизитам
    /// (ФН, ФД, ФПД, ИНН, дата/время, сумма, тип операции).
    /// </summary>
    private static string ComputeCheckUid(Receipt receipt)
    {
        var payload = string.Join("|",
            receipt.FiscalDriveNumber,
            receipt.FiscalDocumentNumber.ToString(CultureInfo.InvariantCulture),
            receipt.FiscalSign,
            receipt.TaxpayerInn,
            receipt.SettlementDate.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture),
            receipt.TotalSum.ToString("0.00", CultureInfo.InvariantCulture),
            ((int)receipt.OperationType).ToString(CultureInfo.InvariantCulture));

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(payload));
        return Convert.ToHexString(hash);
    }

    private static string ComputeRowHash(IEnumerable<RawField> fields)
    {
        var payload = string.Join("|", fields.Select(f => f.Name + "=" + f.Value));
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(payload));
        return Convert.ToHexString(hash);
    }

    private static string OnlyDigits(string value)
    {
        return new string(value.Where(char.IsDigit).ToArray());
    }

    private static bool IsDigits(string value, int minLength, int maxLength)
    {
        return value.Length >= minLength && value.Length <= maxLength && value.All(char.IsDigit);
    }

    private static Dictionary<string, string> BuildAliasMap()
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var (canonical, aliases) in AliasTable)
        {
            foreach (var alias in aliases)
            {
                var key = Normalize(alias);
                if (key.Length > 0)
                {
                    map.TryAdd(key, canonical);
                }
            }
        }

        return map;
    }
}

using System.Collections.Generic;
using System.Globalization;
using System.Linq;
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
        ["FiscalDocType"] = new[]
        {
            "Тип ФД", "ТипФД", "Тип документа", "Тип фискального документа",
            "FiscalDocType", "DocumentType"
        },
        ["ShiftNumber"] = new[]
        {
            "Номер смены", "НомерСмены", "Смена",
            "ShiftNumber", "Shift"
        },
        ["FiscalSign"] = new[]
        {
            "ФП", "ФПД", "Фискальный признак", "Фискальный признак документа",
            "FiscalSign", "FiscalSignDocument", "FPD", "FP"
        },
        ["FiscalDriveNumber"] = new[]
        {
            "ФН", "Номер ФН", "НомерФН", "Номер фискального накопителя", "Заводской номер ФН",
            "FiscalDriveNumber", "FiscalDrive", "FN"
        },
        ["RegistrationNumber"] = new[]
        {
            "ККТ", "РегНомер", "Рег. номер ККТ", "Регистрационный номер ККТ", "Номер ККТ", "РНМ",
            "RegistrationNumber", "KKT", "KktRegNumber", "KKTRegNumber", "RNM"
        },
        ["ShopName"] = new[]
        {
            "Магазин", "Имя магазина", "ИмяМагазина", "Наименование магазина", "Торговая точка",
            "ShopName", "StoreName", "Shop"
        },
        ["CashRegisterName"] = new[]
        {
            "Имя кассы", "ИмяКассы", "Касса", "Наименование кассы",
            "CashRegisterName", "CashboxName", "CashRegister"
        },
        ["SettlementAddress"] = new[]
        {
            "Место расчётов", "Место расчетов", "Адрес расчетов", "Адрес расчётов",
            "Адрес расчетов (тег 1009)", "Адрес расчётов (тег 1009)",
            "SettlementAddress", "Address"
        },
        ["CashierName"] = new[]
        {
            "Кассир", "ФИО кассира", "Имя кассира",
            "CashierName", "Cashier"
        },
        ["CashierInn"] = new[]
        {
            "ИНН кассира", "ИННКассира",
            "CashierInn"
        },
        ["TaxpayerInn"] = new[]
        {
            "ИНН", "ИНН пользователя", "ИНН налогоплательщика",
            "TaxpayerInn", "INN", "UserInn"
        },
        ["TaxpayerName"] = new[]
        {
            "Наименование", "Наименование пользователя", "Наименование организации", "Организация",
            "TaxpayerName", "Name", "Organization"
        },
        ["SettlementDate"] = new[]
        {
            "Дата", "Дата/время", "Дата время", "Дата и время", "Дата расчёта", "Дата расчета",
            "Дата и время расчёта", "ДатаВремяРасчета",
            "SettlementDate", "DateTime", "Date", "ReceiptDate"
        },
        ["OperationType"] = new[]
        {
            "Тип", "Тип операции", "Признак расчёта", "Признак расчета", "Тип расчёта",
            "Operation", "OperationType", "PaymentType"
        },
        ["TotalSum"] = new[]
        {
            "Сумма", "Сумма расчёта", "Сумма расчета", "Сумма документа", "Итог", "Итого",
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
            "СНО", "Система налогообложения", "Тип налогообложения",
            "TaxationSystem", "TaxSystem"
        }
    };

    private static readonly string[] VatRateColumnNames =
    {
        "НДС 10%", "НДС 20%", "НДС 22%",
        "НДС 10/110", "НДС 20/120", "НДС 22/122",
        "НДС 5%", "НДС 7%",
        "НДС 5/105", "НДС 7/107"
    };

    private static readonly string[] ZeroVatColumnNames =
    {
        "Без НДС", "НДС 0%"
    };

    private static readonly HashSet<string> AllVatColumnKeys = BuildVatColumnKeySet();

    private static readonly Dictionary<string, string> AliasToCanonical = BuildAliasMap();

    private static readonly string[] DateFormats =
    {
        "dd.MM.yyyy HH:mm:ss", "dd.MM.yyyy HH:mm", "dd.MM.yyyy",
        "d.M.yyyy H:mm:ss", "d.M.yyyy H:mm", "d.M.yyyy",
        "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-ddTHH:mm:ss.fff", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm", "yyyy-MM-dd",
        "dd/MM/yyyy HH:mm:ss", "dd/MM/yyyy HH:mm", "dd/MM/yyyy",
        "MM/dd/yyyy HH:mm:ss", "MM/dd/yyyy"
    };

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

        var fdText = OnlyDigits(Get(lookup, "FiscalDocumentNumber"));
        if (!long.TryParse(fdText, out var fiscalDocumentNumber) || fiscalDocumentNumber <= 0)
        {
            error = "не указан или некорректен номер фискального документа (ФД)";
            return null;
        }

        var dateText = Get(lookup, "SettlementDate");
        if (!TryParseDate(dateText, out var settlementDate))
        {
            error = $"не удалось прочитать дату расчёта «{dateText}»";
            return null;
        }

        var totalText = Get(lookup, "TotalSum");
        if (!TryParseMoney(totalText, out var total))
        {
            error = $"не удалось прочитать сумму чека «{totalText}»";
            return null;
        }

        if (total <= 0)
        {
            error = "сумма чека должна быть больше нуля";
            return null;
        }

        var warnings = new System.Collections.Generic.List<string>();

        var fiscalSign = NormalizeFiscalSign(Get(lookup, "FiscalSign").Trim());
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
            // В выгрузках ОФД колонка ИНН пользователя отсутствует: это не замечание строки.
            if (HasAnyAlias(lookup, "TaxpayerInn"))
            {
                warnings.Add("не указан ИНН");
            }
        }
        else if (!IsDigits(inn, 10, 12) || (inn.Length != 10 && inn.Length != 12))
        {
            warnings.Add("ИНН должен состоять из 10 или 12 цифр");
        }

        var cash = ParseOptionalMoney(lookup, "CashSum", "наличных", warnings);
        var electronic = ParseOptionalMoney(lookup, "ElectronicSum", "безналичных", warnings);
        var vat = ParseVatSum(lookup, warnings);

        if (cash > 0 && electronic > 0 && Math.Abs(cash + electronic - total) > 0.01m)
        {
            warnings.Add($"наличные и безналичные ({cash + electronic:N2}) не совпадают с итогом ({total:N2})");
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

        var fiscalDocType = Get(lookup, "FiscalDocType").Trim();
        var shiftText = OnlyDigits(Get(lookup, "ShiftNumber"));
        int? shiftNumber = int.TryParse(shiftText, out var parsedShift) && parsedShift > 0 ? parsedShift : null;

        var shopName = Get(lookup, "ShopName").Trim();
        var cashRegisterName = Get(lookup, "CashRegisterName").Trim();
        var settlementAddress = Get(lookup, "SettlementAddress").Trim();
        var cashierName = Get(lookup, "CashierName").Trim();
        var cashierInn = Get(lookup, "CashierInn").Trim();
        var taxpayerName = Get(lookup, "TaxpayerName").Trim();
        var taxationSystem = Get(lookup, "TaxationSystem").Trim();
        var receipt = new Receipt
        {
            FiscalDocumentNumber = fiscalDocumentNumber,
            FiscalDocType = fiscalDocType.Length > 0 ? fiscalDocType : null,
            ShiftNumber = shiftNumber,
            FiscalSign = fiscalSign,
            FiscalDriveNumber = fiscalDrive,
            RegistrationNumber = registrationNumber,
            ShopName = shopName.Length > 0 ? shopName : null,
            CashRegisterName = cashRegisterName.Length > 0 ? cashRegisterName : null,
            SettlementAddress = settlementAddress.Length > 0 ? settlementAddress : null,
            CashierName = cashierName.Length > 0 ? cashierName : null,
            CashierInn = cashierInn.Length > 0 ? cashierInn : null,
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
                    or "RegistrationNumber" or "TaxpayerInn" or "CashierInn",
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

    private static decimal ParseVatSum(
        Dictionary<string, string> lookup,
        System.Collections.Generic.List<string> warnings)
    {
        var directText = Get(lookup, "VatSum");
        if (!string.IsNullOrWhiteSpace(directText))
        {
            if (TryParseMoney(directText, out var directValue))
            {
                return directValue;
            }

            warnings.Add($"не удалось прочитать сумму НДС «{directText}»");
            return 0m;
        }

        var totalVat = 0m;
        foreach (var colName in VatRateColumnNames)
        {
            if (lookup.TryGetValue(Normalize(colName), out var cellText) && !string.IsNullOrWhiteSpace(cellText))
            {
                if (TryParseMoney(cellText, out var partValue))
                {
                    totalVat += partValue;
                }
                else
                {
                    warnings.Add($"не удалось прочитать сумму по колонке «{colName}» («{cellText}»)");
                }
            }
        }

        return totalVat;
    }

    private static decimal ParseOptionalMoney(
        Dictionary<string, string> lookup,
        string canonical,
        string title,
        System.Collections.Generic.List<string> warnings)
    {
        var text = Get(lookup, canonical);
        if (string.IsNullOrWhiteSpace(text))
        {
            return 0m;
        }

        if (TryParseMoney(text, out var value))
        {
            return value;
        }

        warnings.Add($"не удалось прочитать сумму {title} «{text}»");
        return 0m;
    }

    private static OperationType ParseOperation(
        string raw,
        System.Collections.Generic.List<string> warnings)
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

    private static bool HasAnyAlias(Dictionary<string, string> lookup, string canonical)
    {
        if (!AliasTable.TryGetValue(canonical, out var aliases))
        {
            return false;
        }

        return aliases.Any(alias => lookup.ContainsKey(Normalize(alias)));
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

    /// <summary>
    /// В выгрузках ОФД фискальный признак может быть сохранён числом без ведущих нулей
    /// (например, «498758701» вместо «0498758701»). Дополняем его слева нулями до 10 цифр.
    /// </summary>
    private static string NormalizeFiscalSign(string value)
    {
        if (value.Length is > 0 and < 10 && value.All(ch => ch is >= '0' and <= '9'))
        {
            return value.PadLeft(10, '0');
        }

        return value;
    }

    private static string? ResolveCanonical(string fieldName)
    {
        var normalized = Normalize(fieldName);
        if (AliasToCanonical.TryGetValue(normalized, out var canonical))
        {
            return canonical;
        }

        if (AllVatColumnKeys.Contains(normalized))
        {
            return "VatSum";
        }

        return null;
    }

    private static string ResolveDataType(string? canonical, string value)
    {
        return canonical switch
        {
            "FiscalDocumentNumber" or "ShiftNumber" => "integer",
            "SettlementDate" => "date",
            "TotalSum" or "CashSum" or "ElectronicSum" or "VatSum" => "decimal",
            "FiscalSign" or "FiscalDriveNumber" or "RegistrationNumber" or "TaxpayerInn"
                or "CashierInn" or "CashierName" or "ShopName" or "CashRegisterName"
                or "SettlementAddress" or "FiscalDocType" or "TaxationSystem" => "string",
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

    private static HashSet<string> BuildVatColumnKeySet()
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var col in VatRateColumnNames.Concat(ZeroVatColumnNames))
        {
            var key = Normalize(col);
            if (key.Length > 0)
            {
                set.Add(key);
            }
        }

        return set;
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
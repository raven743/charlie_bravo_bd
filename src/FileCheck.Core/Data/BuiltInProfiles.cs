using FileCheck.Core.Models;

namespace FileCheck.Core.Data;

/// <summary>
/// Встроенные профили проверки фискальных документов (CSV и XML).
/// Создаются при инициализации БД, если профиль с таким именем ещё не существует.
/// Защищены от изменения: для собственных наборов полей создаётся копия профиля.
/// </summary>
public static class BuiltInProfiles
{
    public const string CsvProfileName = "Фискальные чеки — CSV (обязательные поля)";
    public const string XmlProfileName = "Фискальные чеки — XML (обязательные поля)";
    public const string OfdCsvProfileName = "Выгрузка ОФД — CSV (обязательные поля)";
    public const string OfdXlsxProfileName = "Выгрузка ОФД — XLSX (обязательные поля)";

    private const string OperationPattern =
        @"(?i)^(приход|возврат[ ]?прихода?|расход|возврат[ ]?расхода?|income|expense|income[ ]?refund|expense[ ]?refund|[1-4])$";

    private static readonly string[] DateAliases =
    {
        "Дата", "Дата/время", "Дата время", "Дата и время", "Дата расчёта", "Дата расчета",
        "Дата и время расчёта", "ДатаВремяРасчета",
        "Date", "DateTime", "ReceiptDate", "SettlementDate"
    };

    private static readonly string[] FdAliases =
    {
        "ФД", "НомерФД", "Номер документа", "НомерДокумента",
        "FD", "Fd", "FiscalDocumentNumber", "FiscalDocument", "DocumentNumber"
    };

    private static readonly string[] FpdAliases =
    {
        "ФПД", "ФП", "ФискальныйПризнак", "Фискальный признак", "Фискальный признак документа",
        "FPD", "Fpd", "FiscalSign", "FiscalSignDocument"
    };

    private static readonly string[] FnAliases =
    {
        "ФН", "НомерФН", "Номер ФН", "Номер фискального накопителя", "Заводской номер ФН",
        "FN", "Fn", "FiscalDrive", "FiscalDriveNumber"
    };

    private static readonly string[] KktAliases =
    {
        "ККТ", "РегНомер", "Рег. номер ККТ", "Регистрационный номер ККТ", "Номер ККТ", "РНМ",
        "KKT", "KktRegNumber", "KKTRegNumber", "RegistrationNumber"
    };

    private static readonly string[] InnAliases =
    {
        "ИНН", "ИНН пользователя", "ИНН налогоплательщика",
        "INN", "Inn", "TaxpayerInn", "UserInn"
    };

    private static readonly string[] NameAliases =
    {
        "Наименование", "Наименование пользователя", "Наименование организации", "Покупатель",
        "Name", "Buyer", "TaxpayerName", "Organization"
    };

    private static readonly string[] OperationAliases =
    {
        "Тип", "Тип операции", "Признак расчёта", "Признак расчета", "Тип расчёта",
        "Operation", "OperationType", "PaymentType"
    };

    private static readonly string[] TotalAliases =
    {
        "Сумма", "Сумма расчёта", "Сумма расчета", "Сумма документа", "Итог", "Итого",
        "Sum", "Total", "TotalSum"
    };

    private static readonly string[] CashAliases =
    {
        "Наличными", "Сумма наличными", "Наличные",
        "Cash", "CashSum"
    };

    private static readonly string[] ElectronicAliases =
    {
        "Безналичными", "Сумма безналичными", "Безнал", "Электронными",
        "Electronic", "ElectronicSum"
    };

    private static readonly string[] VatAliases =
    {
        "НДС", "Сумма НДС", "НДС итог",
        "VAT", "Vat", "VatSum"
    };

    private static readonly string[] TaxSystemAliases =
    {
        "СНО", "Система налогообложения", "Тип налогообложения",
        "TaxSystem", "TaxationSystem"
    };

    /// <summary>Создаёт встроенные профили, если их ещё нет в БД. Возвращает число добавленных.</summary>
    public static int EnsureSeeded(FileCheckDbContext db)
    {
        var existingNames = db.Profiles
            .Select(p => p.Name)
            .ToList()
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var added = 0;
        var now = DateTime.Now;

        if (!existingNames.Contains(CsvProfileName))
        {
            db.Profiles.Add(CreateCsvProfile(now));
            added++;
        }

        if (!existingNames.Contains(XmlProfileName))
        {
            db.Profiles.Add(CreateXmlProfile(now));
            added++;
        }

        if (!existingNames.Contains(OfdCsvProfileName))
        {
            db.Profiles.Add(CreateOfdProfile(FileFormat.Csv, OfdCsvProfileName, now));
            added++;
        }

        if (!existingNames.Contains(OfdXlsxProfileName))
        {
            db.Profiles.Add(CreateOfdProfile(FileFormat.Xlsx, OfdXlsxProfileName, now));
            added++;
        }

        if (added > 0)
        {
            db.SaveChanges();
        }

        return added;
    }

    /// <summary>
    /// Профиль для выгрузки ОФД (CSV или XLSX): ИНН пользователя в такой выгрузке отсутствует,
    /// поэтому он необязателен; проверяются ФД, ФП, ФН, РНМ, дата, признак расчёта и итог.
    /// </summary>
    public static ValidationProfile CreateOfdProfile(FileFormat format, string name, DateTime now)
    {
        var formatText = DisplayText.Format(format);
        return new ValidationProfile
        {
            Name = name,
            Format = format,
            Description = $"Проверка выгрузки ОФД ({formatText}): обязательные ФД, ФП, ФН, РНМ, дата/время, " +
                          "признак расчёта и итог; ИНН пользователя в выгрузке ОФД не содержится и не требуется. " +
                          "Дополнительно контролируются форматы наличных, электронных, НДС и СНО.",
            IsBuiltIn = true,
            CreatedAt = now,
            UpdatedAt = now,
            Rules = new List<ValidationRule>
            {
                Rule("НомерФД", "Номер фискального документа (ФД)", FdAliases, FieldDataType.Integer, required: true, minValue: 1, maxValue: 999999999),
                Rule("ФискальныйПризнак", "Фискальный признак документа (ФП / ФПД)", FpdAliases, FieldDataType.Fpd, required: true),
                Rule("НомерФН", "Номер фискального накопителя (ФН)", FnAliases, FieldDataType.Fn, required: true),
                Rule("РегНомерККТ", "Регистрационный номер ККТ (РНМ)", KktAliases, FieldDataType.Kkt, required: true),
                Rule("ИНН", "ИНН пользователя (необязательно для ОФД)", InnAliases, FieldDataType.Inn, required: false),
                Rule("Наименование", "Покупатель / пользователь", NameAliases, FieldDataType.String, required: false, maxLength: 300),
                Rule("ДатаРасчета", "Дата и время расчёта", DateAliases, FieldDataType.Date, required: true),
                Rule("ТипОперации", "Тип операции (признак расчёта)", OperationAliases, FieldDataType.String, required: true, pattern: OperationPattern),
                Rule("Сумма", "Итоговая сумма расчёта", TotalAliases, FieldDataType.Decimal, required: true, minValue: 0.01m, maxValue: 999999999999m),
                Rule("Наличными", "Сумма наличными", CashAliases, FieldDataType.Decimal, required: false, minValue: 0m, maxValue: 999999999999m),
                Rule("Безналичными", "Сумма безналичными", ElectronicAliases, FieldDataType.Decimal, required: false, minValue: 0m, maxValue: 999999999999m),
                Rule("НДС", "Сумма НДС", VatAliases, FieldDataType.Decimal, required: false, minValue: 0m, maxValue: 999999999999m),
                Rule("СНО", "Система налогообложения", TaxSystemAliases, FieldDataType.String, required: false, maxLength: 100)
            }
        };
    }

    public static ValidationProfile CreateCsvProfile(DateTime now)
    {
        var profile = new ValidationProfile
        {
            Name = CsvProfileName,
            Format = FileFormat.Csv,
            Description = "Проверка структуры CSV-выгрузки фискальных чеков и обязательных полей: " +
                          "ФД, ФПД, ФН, рег. № ККТ, ИНН, дата расчёта, тип операции, итоговая сумма. " +
                          "Дополнительно контролируются форматы необязательных полей (наличные, безналичные, НДС, СНО, покупатель).",
            IsBuiltIn = true,
            CreatedAt = now,
            UpdatedAt = now,
            Rules = new List<ValidationRule>
            {
                Rule("НомерФД", "Номер фискального документа (ФД)", FdAliases, FieldDataType.Integer, required: true, minValue: 1, maxValue: 999999999),
                Rule("ФискальныйПризнак", "Фискальный признак документа (ФПД)", FpdAliases, FieldDataType.Fpd, required: true),
                Rule("НомерФН", "Номер фискального накопителя (ФН)", FnAliases, FieldDataType.Fn, required: true),
                Rule("РегНомерККТ", "Регистрационный номер ККТ", KktAliases, FieldDataType.Kkt, required: true),
                Rule("ИНН", "ИНН пользователя", InnAliases, FieldDataType.Inn, required: true),
                Rule("Наименование", "Наименование пользователя (организации)", NameAliases, FieldDataType.String, required: false, maxLength: 300),
                Rule("ДатаРасчета", "Дата и время расчёта", DateAliases, FieldDataType.Date, required: true),
                Rule("ТипОперации", "Тип операции (признак расчёта)", OperationAliases, FieldDataType.String, required: true, pattern: OperationPattern),
                Rule("Сумма", "Итоговая сумма расчёта", TotalAliases, FieldDataType.Decimal, required: true, minValue: 0.01m, maxValue: 999999999999m),
                Rule("Наличными", "Сумма наличными", CashAliases, FieldDataType.Decimal, required: false, minValue: 0m, maxValue: 999999999999m),
                Rule("Безналичными", "Сумма безналичными", ElectronicAliases, FieldDataType.Decimal, required: false, minValue: 0m, maxValue: 999999999999m),
                Rule("НДС", "Сумма НДС", VatAliases, FieldDataType.Decimal, required: false, minValue: 0m, maxValue: 999999999999m),
                Rule("СНО", "Система налогообложения", TaxSystemAliases, FieldDataType.String, required: false, maxLength: 100)
            }
        };

        return profile;
    }

    public static ValidationProfile CreateXmlProfile(DateTime now)
    {
        var profile = new ValidationProfile
        {
            Name = XmlProfileName,
            Format = FileFormat.Xml,
            RecordElements = ValidationProfile.DefaultXmlRecordElements,
            Description = "Проверка XML-выгрузки фискальных чеков: корректность XML, наличие записей и обязательных полей " +
                          "в каждой записи (ФД, ФПД, ФН, рег. № ККТ, ИНН, дата расчёта, тип операции, итоговая сумма), " +
                          "а также форматы необязательных полей. Поля ищутся по локальным именам элементов/атрибутов и пути (Requisites.Total).",
            IsBuiltIn = true,
            CreatedAt = now,
            UpdatedAt = now,
            Rules = new List<ValidationRule>
            {
                Rule("Fd", "Номер фискального документа (ФД)", FdAliases, FieldDataType.Integer, required: true, minValue: 1, maxValue: 999999999),
                Rule("Fpd", "Фискальный признак документа (ФПД)", FpdAliases, FieldDataType.Fpd, required: true),
                Rule("Fn", "Номер фискального накопителя (ФН)", FnAliases, FieldDataType.Fn, required: true),
                Rule("KktRegNumber", "Регистрационный номер ККТ", KktAliases, FieldDataType.Kkt, required: true),
                Rule("Inn", "ИНН пользователя", InnAliases, FieldDataType.Inn, required: true),
                Rule("Buyer", "Наименование пользователя (организации)", NameAliases, FieldDataType.String, required: false, maxLength: 300),
                Rule("DateTime", "Дата и время расчёта", DateAliases, FieldDataType.Date, required: true),
                Rule("Operation", "Тип операции (признак расчёта)", OperationAliases, FieldDataType.String, required: true, pattern: OperationPattern),
                Rule("Total", "Итоговая сумма расчёта", TotalAliases, FieldDataType.Decimal, required: true, minValue: 0.01m, maxValue: 999999999999m),
                Rule("Cash", "Сумма наличными", CashAliases, FieldDataType.Decimal, required: false, minValue: 0m, maxValue: 999999999999m),
                Rule("Electronic", "Сумма безналичными", ElectronicAliases, FieldDataType.Decimal, required: false, minValue: 0m, maxValue: 999999999999m),
                Rule("Vat", "Сумма НДС", VatAliases, FieldDataType.Decimal, required: false, minValue: 0m, maxValue: 999999999999m),
                Rule("TaxSystem", "Система налогообложения", TaxSystemAliases, FieldDataType.String, required: false, maxLength: 100)
            }
        };

        return profile;
    }

    private static ValidationRule Rule(
        string fieldName,
        string title,
        string[] aliases,
        FieldDataType dataType,
        bool required,
        int? minLength = null,
        int? maxLength = null,
        string? pattern = null,
        decimal? minValue = null,
        decimal? maxValue = null)
    {
        var aliasList = new List<string>();
        foreach (var alias in aliases)
        {
            if (!alias.Equals(fieldName, StringComparison.OrdinalIgnoreCase)
                && !aliasList.Contains(alias, StringComparer.OrdinalIgnoreCase))
            {
                aliasList.Add(alias);
            }
        }

        return new ValidationRule
        {
            FieldName = fieldName,
            Title = title,
            Aliases = aliasList.Count > 0 ? string.Join("; ", aliasList) : null,
            DataType = dataType,
            IsRequired = required,
            IsEnabled = true,
            MinLength = minLength,
            MaxLength = maxLength,
            Pattern = pattern,
            MinValue = minValue,
            MaxValue = maxValue
        };
    }
}

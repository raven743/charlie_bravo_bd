using System.Text;
using DataVault.Core.Models;

namespace DataVault.Core.Recognition;

/// <summary>
/// Нормализация имён полей и сопоставление русских/английских названий
/// с типовыми полями результата распознавания.
/// </summary>
internal static class FieldAliases
{
    private static readonly Dictionary<string, string> Aliases = BuildAliases();

    /// <summary>Имя без регистра, пробелов и знаков препинания; «ё» → «е».</summary>
    public static string NormalizeName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(value.Length);
        foreach (var raw in value.Trim().ToLowerInvariant())
        {
            var ch = raw == 'ё' ? 'е' : raw;
            if (char.IsLetterOrDigit(ch))
            {
                builder.Append(ch);
            }
        }

        return builder.ToString();
    }

    /// <summary>Возвращает каноническое имя поля или <c>null</c> для неизвестного имени.</summary>
    public static string? Resolve(string? name)
    {
        var key = NormalizeName(name);
        return key.Length > 0 && Aliases.TryGetValue(key, out var canonical) ? canonical : null;
    }

    /// <summary>Записывает значение поля в черновик распознанной записи.</summary>
    public static void Apply(RecognitionDraft draft, string canonical, string? value)
    {
        switch (canonical)
        {
            case "documentNumber":
                draft.DocumentNumber = value;
                break;
            case "fiscalSign":
                draft.FiscalSign = value;
                break;
            case "fiscalDriveNumber":
                draft.FiscalDriveNumber = value;
                break;
            case "kktRegNumber":
                draft.KktRegNumber = value;
                break;
            case "inn":
                draft.Inn = value;
                break;
            case "buyerName":
                draft.BuyerName = value;
                break;
            case "receiptDate":
                draft.ReceiptDate = value;
                break;
            case "operationType":
                draft.OperationType = value;
                break;
            case "total":
                draft.Total = value;
                break;
            case "cash":
                draft.Cash = value;
                break;
            case "electronic":
                draft.Electronic = value;
                break;
            case "vat":
                draft.Vat = value;
                break;
            case "taxSystem":
                draft.TaxSystem = value;
                break;
            case "confidence":
                // Неразборчивое значение помечаем как -1, чтобы проверка отклонила запись.
                draft.Confidence = RecognitionValueParser.TryParseConfidence(value, out var confidence) ? confidence : -1;
                break;
            case "recordNumber":
                draft.RecordNumber = int.TryParse(value, out var number) ? number : 0;
                break;
            case "sourceFileName":
                draft.SourceFileName = value;
                break;
            case "rawPayload":
                draft.RawPayload = value;
                break;
        }
    }

    private static Dictionary<string, string> BuildAliases()
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);

        Add(map, "documentNumber", "НомерФД", "ФД", "Номер документа", "Номер документа ФД", "FD", "Fd", "DocumentNumber", "FiscalDocumentNumber", "DocNumber");
        Add(map, "fiscalSign", "ФПД", "ФП", "ФискальныйПризнак", "Фискальный признак", "Фискальный признак документа", "FPD", "FiscalSign", "FP");
        Add(map, "fiscalDriveNumber", "ФН", "НомерФН", "Номер ФН", "Номер фискального накопителя", "FN", "FiscalDriveNumber");
        Add(map, "kktRegNumber", "ККТ", "РегНомер", "РегНомерККТ", "Рег. номер ККТ", "Регистрационный номер ККТ", "РНМ", "KKT", "KktRegNumber", "RegistrationNumber", "RNM");
        Add(map, "inn", "ИНН", "ИНН пользователя", "INN", "Inn", "TaxpayerInn");
        Add(map, "buyerName", "Наименование", "Покупатель", "Наименование пользователя", "Name", "Buyer", "BuyerName", "TaxpayerName");
        Add(map, "receiptDate", "Дата", "Дата/время", "Дата время", "Дата и время", "ДатаРасчета", "Дата расчета", "Дата и время расчета", "DateTime", "ReceiptDate", "Date");
        Add(map, "operationType", "Тип", "ТипОперации", "Тип операции", "ПризнакРасчета", "Признак расчета", "Operation", "OperationType");
        Add(map, "total", "Сумма", "СуммаРасчета", "Сумма расчета", "Итог", "Итого", "Sum", "Total");
        Add(map, "cash", "Наличными", "Наличные", "Cash", "CashSum");
        Add(map, "electronic", "Безналичными", "Безнал", "Электронными", "Electronic", "ElectronicSum");
        Add(map, "vat", "НДС", "СуммаНДС", "Сумма НДС", "VAT", "Vat", "VatSum");
        Add(map, "taxSystem", "СНО", "СистемаНалогообложения", "Система налогообложения", "Тип налогообложения", "TaxSystem", "TaxationSystem");
        Add(map, "confidence", "Уверенность", "Достоверность", "Confidence", "Score", "Probability");
        Add(map, "recordNumber", "Номер", "№", "RecordNumber", "Row", "Index");
        Add(map, "sourceFileName", "Файл", "ИмяФайла", "SourceFile", "FileName");
        Add(map, "rawPayload", "ИсходныйТекст", "Исходный текст", "Raw", "RawPayload", "RawText", "Original");

        return map;
    }

    private static void Add(Dictionary<string, string> map, string canonical, params string[] aliases)
    {
        foreach (var alias in aliases)
        {
            var key = NormalizeName(alias);
            if (key.Length > 0)
            {
                map[key] = canonical;
            }
        }
    }
}

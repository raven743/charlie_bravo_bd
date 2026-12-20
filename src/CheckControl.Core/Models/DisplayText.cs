using System.Globalization;

namespace CheckControl.Core.Models;

/// <summary>Человекочитаемые подписи и форматирование значений для перечислений и моделей.</summary>
public static class DisplayText
{
    /// <summary>
    /// Фиксированная культура отображения (ru-RU). Не изменяет глобальную культуру
    /// потока/приложения, поэтому приложение одинаково выглядит на любой системе.
    /// </summary>
    public static CultureInfo Culture { get; } = CultureInfo.GetCultureInfo("ru-RU");

    public static string PackageStatusText(PackageStatus status) => status switch
    {
        PackageStatus.Processing => "Обработка",
        PackageStatus.Processed => "Обработан",
        PackageStatus.PartiallyProcessed => "Частично обработан",
        PackageStatus.Failed => "Ошибка",
        _ => status.ToString()
    };

    public static string Operation(OperationType operation) => operation switch
    {
        OperationType.Income => "Приход",
        OperationType.Expense => "Расход",
        OperationType.IncomeRefund => "Возврат прихода",
        OperationType.ExpenseRefund => "Возврат расхода",
        _ => operation.ToString()
    };

    public static string Validation(ValidationStatus status) => status switch
    {
        ValidationStatus.Valid => "Успешно",
        ValidationStatus.Warning => "Предупреждение",
        ValidationStatus.Error => "Ошибка",
        _ => status.ToString()
    };

    public static string RowStatusText(RowStatus status) => status switch
    {
        RowStatus.Success => "Успешно",
        RowStatus.Warning => "Предупреждение",
        RowStatus.Error => "Ошибка",
        _ => status.ToString()
    };

    public static string ImportLevel(ImportLogLevel level) => level switch
    {
        ImportLogLevel.Info => "Информация",
        ImportLogLevel.Warning => "Предупреждение",
        ImportLogLevel.Error => "Ошибка",
        _ => level.ToString()
    };

    public static string ImportStageText(ImportStage stage) => stage switch
    {
        ImportStage.Parse => "Разбор",
        ImportStage.Validate => "Проверка",
        ImportStage.Save => "Сохранение",
        _ => stage.ToString()
    };

    public static string RowIssue(RowIssueType issue) => issue switch
    {
        RowIssueType.None => "—",
        RowIssueType.InvalidRow => "Некорректная строка",
        RowIssueType.ValidationWarning => "Замечания к реквизитам",
        RowIssueType.DuplicateInFile => "Дубль в файле",
        RowIssueType.DuplicateImported => "Дубль ранее импортированного чека",
        RowIssueType.FileParseError => "Ошибка разбора файла",
        _ => issue.ToString()
    };

    public static string Format(FileFormat format) => format switch
    {
        FileFormat.Csv => "CSV",
        FileFormat.Xml => "XML",
        FileFormat.Xlsx => "XLSX",
        _ => format.ToString()
    };

    public static string DataType(string dataType) => dataType switch
    {
        "string" => "строка",
        "decimal" => "число",
        "integer" => "целое",
        "date" => "дата",
        _ => dataType
    };
}

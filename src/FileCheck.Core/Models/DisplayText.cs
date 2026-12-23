using System.Globalization;

namespace FileCheck.Core.Models;

/// <summary>
/// Человекочитаемые подписи и форматирование значений. Модуль не меняет культуру
/// приложения-хоста: все даты и числа форматируются через <see cref="Culture"/> (ru-RU).
/// </summary>
public static class DisplayText
{
    /// <summary>Фиксированная культура отображения компонента (ru-RU).</summary>
    public static CultureInfo Culture { get; } = CultureInfo.GetCultureInfo("ru-RU");

    public static string Format(FileFormat format) => format switch
    {
        FileFormat.Csv => "CSV",
        FileFormat.Xml => "XML",
        FileFormat.Xlsx => "XLSX",
        _ => format.ToString()
    };

    public static string DataType(FieldDataType dataType) => dataType switch
    {
        FieldDataType.String => "строка",
        FieldDataType.Integer => "целое число",
        FieldDataType.Decimal => "число (decimal)",
        FieldDataType.Date => "дата / дата-время",
        FieldDataType.Inn => "ИНН (10 или 12 цифр)",
        FieldDataType.Fpd => "ФПД (10 цифр)",
        FieldDataType.Fn => "ФН (10–16 цифр)",
        FieldDataType.Kkt => "рег. № ККТ (14–16 цифр)",
        _ => dataType.ToString()
    };

    public static string Severity(IssueSeverity severity) => severity switch
    {
        IssueSeverity.Error => "Ошибка",
        IssueSeverity.Warning => "Предупреждение",
        _ => severity.ToString()
    };

    public static string Scope(IssueScope scope) => scope switch
    {
        IssueScope.Structure => "Структура файла",
        IssueScope.Header => "Заголовок / поля",
        IssueScope.Record => "Запись",
        _ => scope.ToString()
    };

    public static string RunStatusText(RunStatus status) => status switch
    {
        RunStatus.Passed => "Пройдена",
        RunStatus.PassedWithWarnings => "С замечаниями",
        RunStatus.Failed => "Не пройдена",
        _ => status.ToString()
    };
}

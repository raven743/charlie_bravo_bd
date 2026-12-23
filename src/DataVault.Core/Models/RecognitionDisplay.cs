using System.Globalization;

namespace DataVault.Core.Models;

/// <summary>
/// Человекочитаемые подписи и форматирование значений. Модуль не меняет культуру
/// приложения-хоста: все даты и числа форматируются через <see cref="Culture"/> (ru-RU).
/// </summary>
public static class RecognitionDisplay
{
    /// <summary>Фиксированная культура отображения компонента (ru-RU).</summary>
    public static CultureInfo Culture { get; } = CultureInfo.GetCultureInfo("ru-RU");

    public static string Format(RecognitionSourceFormat format) => format switch
    {
        RecognitionSourceFormat.Json => "JSON",
        RecognitionSourceFormat.Csv => "CSV",
        RecognitionSourceFormat.Xlsx => "XLSX",
        RecognitionSourceFormat.Manual => "Ручной ввод",
        RecognitionSourceFormat.Demo => "Демо",
        _ => format.ToString()
    };

    public static string BatchStatus(RecognitionBatchStatus status) => status switch
    {
        RecognitionBatchStatus.Saved => "Сохранён",
        RecognitionBatchStatus.PartiallySaved => "Сохранён частично",
        RecognitionBatchStatus.Rejected => "Отклонён",
        _ => status.ToString()
    };

    public static string Severity(RecognitionIssueSeverity severity) => severity switch
    {
        RecognitionIssueSeverity.Error => "Ошибка",
        RecognitionIssueSeverity.Warning => "Предупреждение",
        _ => severity.ToString()
    };

    public static string Scope(RecognitionIssueScope scope) => scope switch
    {
        RecognitionIssueScope.Batch => "Пакет",
        RecognitionIssueScope.Record => "Запись",
        _ => scope.ToString()
    };

    /// <summary>Понятное название операции расчёта (коды 1–4 и текстовые значения).</summary>
    public static string Operation(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "—";
        }

        return value.Trim() switch
        {
            "1" => "Приход",
            "2" => "Возврат прихода",
            "3" => "Расход",
            "4" => "Возврат расхода",
            var text => text
        };
    }

    public static string Money(decimal value) => value.ToString("N2", Culture);

    public static string Confidence(double value) => (value * 100).ToString("N0", Culture) + " %";

    public static string Date(DateTime value) => value.ToString("dd.MM.yyyy HH:mm", Culture);

    public static string ShortDate(DateTime value) => value.ToString("dd.MM.yyyy", Culture);
}

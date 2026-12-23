namespace DataVault.Core.Models;

/// <summary>
/// Одна запись результата распознавания, передаваемая модулю на проверку и сохранение.
/// Значения намеренно строковые: распознаватель может отдать их в произвольном формате,
/// а модуль сам разбирает числа, даты и проверяет обязательные поля.
/// </summary>
public sealed class RecognitionDraft
{
    /// <summary>Номер записи в исходном результате (если 0 — будет присвоен по порядку).</summary>
    public int RecordNumber { get; set; }

    /// <summary>Уверенность распознавания от 0 до 1. Если не задана, считается равной 1.</summary>
    public double? Confidence { get; set; }

    /// <summary>Номер фискального документа (ФД).</summary>
    public string? DocumentNumber { get; set; }

    /// <summary>Фискальный признак документа (ФПД).</summary>
    public string? FiscalSign { get; set; }

    /// <summary>Номер фискального накопителя (ФН).</summary>
    public string? FiscalDriveNumber { get; set; }

    /// <summary>Регистрационный номер ККТ.</summary>
    public string? KktRegNumber { get; set; }

    /// <summary>ИНН пользователя.</summary>
    public string? Inn { get; set; }

    /// <summary>Наименование покупателя (пользователя).</summary>
    public string? BuyerName { get; set; }

    /// <summary>Дата и время расчёта в текстовом виде.</summary>
    public string? ReceiptDate { get; set; }

    /// <summary>Тип операции (признак расчёта).</summary>
    public string? OperationType { get; set; }

    /// <summary>Итоговая сумма расчёта.</summary>
    public string? Total { get; set; }

    /// <summary>Сумма наличными.</summary>
    public string? Cash { get; set; }

    /// <summary>Сумма безналичными.</summary>
    public string? Electronic { get; set; }

    /// <summary>Сумма НДС.</summary>
    public string? Vat { get; set; }

    /// <summary>Система налогообложения.</summary>
    public string? TaxSystem { get; set; }

    /// <summary>Имя исходного файла распознавания для этой записи.</summary>
    public string? SourceFileName { get; set; }

    /// <summary>Исходный фрагмент распознавания (сохраняется с ограничением длины).</summary>
    public string? RawPayload { get; set; }

    /// <summary>
    /// Дополнительные поля, не вошедшие в типовой набор (позиции чека, служебные признаки и т. п.).
    /// Сохраняются в БД как JSON.
    /// </summary>
    public Dictionary<string, string?>? ExtraFields { get; set; }
}

/// <summary>
/// Пакет результатов распознавания: метаданные источника и набор записей.
/// Именно этот объект передаётся в <c>DataVaultService.SaveBatch</c>.
/// </summary>
public sealed class RecognitionBatchInput
{
    /// <summary>Имя источника (например, имя JSON/CSV-файла).</summary>
    public string SourceName { get; set; } = string.Empty;

    /// <summary>Полный путь к исходному файлу (необязательно).</summary>
    public string? SourcePath { get; set; }

    /// <summary>Формат источника.</summary>
    public RecognitionSourceFormat Format { get; set; } = RecognitionSourceFormat.Manual;

    /// <summary>Дата и время распознавания. Если не задана — используется время сохранения.</summary>
    public DateTime RecognizedAt { get; set; }

    /// <summary>Наименование распознавателя.</summary>
    public string? RecognizerName { get; set; }

    /// <summary>Версия распознавателя.</summary>
    public string? RecognizerVersion { get; set; }

    /// <summary>Комментарий к пакету.</summary>
    public string? Comment { get; set; }

    /// <summary>SHA-256 исходного файла (необязательно).</summary>
    public string? SourceHash { get; set; }

    /// <summary>
    /// Требовать ИНН пользователя для записей этого источника. <c>null</c> — по политике приёма;
    /// <c>false</c> — источник не содержит ИНН пользователя (например, выгрузка ОФД).
    /// </summary>
    public bool? RequireInn { get; set; }

    /// <summary>Записи результата распознавания.</summary>
    public List<RecognitionDraft> Records { get; set; } = new();
}

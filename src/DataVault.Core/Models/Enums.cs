namespace DataVault.Core.Models;

/// <summary>Источник пакета результатов распознавания.</summary>
public enum RecognitionSourceFormat
{
    /// <summary>JSON-файл с результатами распознавания.</summary>
    Json,

    /// <summary>CSV-файл с результатами распознавания.</summary>
    Csv,

    /// <summary>Книга Excel (XLSX) с выгрузкой чеков.</summary>
    Xlsx,

    /// <summary>Данные переданы программно (интеграция с модулем распознавания).</summary>
    Manual,

    /// <summary>Демонстрационный пакет.</summary>
    Demo
}

/// <summary>Итог сохранения пакета распознавания.</summary>
public enum RecognitionBatchStatus
{
    /// <summary>Все записи корректны и сохранены.</summary>
    Saved,

    /// <summary>Часть записей сохранена, часть отклонена или оказалась дубликатами.</summary>
    PartiallySaved,

    /// <summary>Ни одна запись не сохранена.</summary>
    Rejected
}

/// <summary>Важность замечания пакета распознавания.</summary>
public enum RecognitionIssueSeverity
{
    /// <summary>Ошибка: запись не сохранена.</summary>
    Error,

    /// <summary>Предупреждение: запись сохранена, но требует внимания.</summary>
    Warning
}

/// <summary>Область замечания.</summary>
public enum RecognitionIssueScope
{
    /// <summary>Пакет целиком (например, пустой список записей).</summary>
    Batch,

    /// <summary>Конкретная распознанная запись.</summary>
    Record
}

using System.ComponentModel.DataAnnotations.Schema;

namespace CheckControl.Core.Models;

/// <summary>
/// Событие импорта пакета (ER: IMPORT_LOGS).
/// Фиксирует этап, уровень, пользователя и итог обработки файла.
/// </summary>
public class ImportLog
{
    public long Id { get; set; }

    /// <summary>Пакет импорта, к которому относится событие.</summary>
    public int ImportPackageId { get; set; }

    public ImportPackage? ImportPackage { get; set; }

    /// <summary>Дата и время события.</summary>
    public DateTime EventTime { get; set; }

    /// <summary>Уровень события: Info / Warning / Error.</summary>
    public ImportLogLevel Level { get; set; }

    /// <summary>Этап импорта: Parse / Validate / Save.</summary>
    public ImportStage Stage { get; set; }

    /// <summary>Пользователь, выполнивший импорт.</summary>
    public string OperatorUser { get; set; } = string.Empty;

    /// <summary>Краткий итог события.</summary>
    public string Summary { get; set; } = string.Empty;

    /// <summary>Строки журнала, привязанные к этому событию.</summary>
    public List<RowLog> RowLogs { get; set; } = new();

    [NotMapped]
    public string LevelText => DisplayText.ImportLevel(Level);

    [NotMapped]
    public string StageText => DisplayText.ImportStageText(Stage);

    [NotMapped]
    public string PackageName => ImportPackage?.FileName ?? "—";

    [NotMapped]
    public string EventTimeText => EventTime.ToString("dd.MM.yyyy HH:mm:ss", DisplayText.Culture);
}

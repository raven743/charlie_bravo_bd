using System.ComponentModel.DataAnnotations.Schema;

namespace CheckControl.Core.Models;

/// <summary>
/// Журнал результата обработки одной строки файла.
/// Фиксирует источник импорта и результат: успешно / предупреждение / ошибка.
/// </summary>
public class RowLog
{
    public long Id { get; set; }

    /// <summary>Пакет импорта, к которому относится строка.</summary>
    public int ImportPackageId { get; set; }

    public ImportPackage? ImportPackage { get; set; }

    /// <summary>Событие импорта, в рамках которого обработана строка (ER: IMPORT_LOGS).</summary>
    public long ImportLogId { get; set; }

    public ImportLog? ImportLog { get; set; }

    /// <summary>Номер строки/записи в исходном файле.</summary>
    public int SourceLine { get; set; }

    /// <summary>Краткий фрагмент исходной строки для диагностики.</summary>
    public string? RawSnippet { get; set; }

    /// <summary>Результат обработки строки.</summary>
    public RowStatus Status { get; set; }

    /// <summary>Причина проблемы: некорректные данные, дубль в файле или в БД, замечания.</summary>
    public RowIssueType IssueType { get; set; }

    /// <summary>Пояснение результата (замечания, причина ошибки, признак повтора).</summary>
    public string Message { get; set; } = string.Empty;

    /// <summary>Уникальный идентификатор чека, если он был вычислен.</summary>
    public string? CheckUid { get; set; }

    /// <summary>Имя файла-источника.</summary>
    public string SourceFile { get; set; } = string.Empty;

    [NotMapped]
    public string StatusText => DisplayText.RowStatusText(Status);

    [NotMapped]
    public string IssueText => DisplayText.RowIssue(IssueType);

    [NotMapped]
    public bool IsDuplicate => IssueType is RowIssueType.DuplicateInFile or RowIssueType.DuplicateImported;

    [NotMapped]
    public bool IsProblem => Status != RowStatus.Success;

    [NotMapped]
    public string PackageName => ImportPackage?.FileName ?? "—";

    [NotMapped]
    public string ShortUid => string.IsNullOrEmpty(CheckUid)
        ? "—"
        : (CheckUid.Length > 12 ? CheckUid[..12] + "…" : CheckUid);
}

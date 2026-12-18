using CheckControl.Core.Models;

namespace CheckControl.Core.Import;

/// <summary>Итог импорта одного файла.</summary>
public sealed class ImportResult
{
    /// <summary>Пакет создан (полностью или частично импортирован).</summary>
    public bool Success { get; init; }

    /// <summary>Файл с таким содержимым уже импортирован ранее.</summary>
    public bool IsDuplicate { get; init; }

    public int PackageId { get; init; }

    public string FileName { get; init; } = string.Empty;

    public int TotalRecords { get; init; }

    public int ImportedRecords { get; init; }

    public int RejectedRecords { get; init; }

    /// <summary>Строк, принятых с замечаниями.</summary>
    public int WarningRecords { get; init; }

    /// <summary>Повторных чеков, пропущенных при импорте.</summary>
    public int DuplicateRecords { get; init; }

    public PackageStatus Status { get; init; }

    public string Message { get; init; } = string.Empty;

    public IReadOnlyList<string> Errors { get; init; } = Array.Empty<string>();

    public static ImportResult Failed(string fileName, string message, int packageId = 0) => new()
    {
        Success = false,
        PackageId = packageId,
        FileName = fileName,
        Status = PackageStatus.Failed,
        Message = message
    };

    public static ImportResult Duplicate(ImportPackage existing) => new()
    {
        Success = false,
        IsDuplicate = true,
        PackageId = existing.Id,
        FileName = existing.FileName,
        TotalRecords = existing.TotalRecords,
        ImportedRecords = existing.ImportedRecords,
        RejectedRecords = existing.RejectedRecords,
        WarningRecords = existing.WarningRecords,
        DuplicateRecords = existing.DuplicateRecords,
        Status = existing.Status,
        Message = $"Файл уже импортирован ранее: пакет №{existing.Id} «{existing.FileName}» " +
                  $"от {existing.ImportedAt:dd.MM.yyyy HH:mm}. Удалите пакет, чтобы загрузить файл повторно."
    };
}

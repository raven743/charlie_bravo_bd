using System.ComponentModel.DataAnnotations.Schema;

namespace FiscalImport.Core.Models;

/// <summary>
/// Пакет импорта — один загруженный файл (CSV/XML) с чеками.
/// Верхний уровень иерархии: пакет → чеки → исходные реквизиты.
/// </summary>
public class ImportPackage
{
    public int Id { get; set; }

    /// <summary>Имя исходного файла (без пути).</summary>
    public string FileName { get; set; } = string.Empty;

    /// <summary>Формат файла: CSV или XML.</summary>
    public FileFormat Format { get; set; }

    /// <summary>Размер файла в байтах.</summary>
    public long FileSizeBytes { get; set; }

    /// <summary>SHA-256 содержимого файла — защита от повторного импорта.</summary>
    public string FileHash { get; set; } = string.Empty;

    /// <summary>Дата и время импорта пакета.</summary>
    public DateTime ImportedAt { get; set; }

    /// <summary>Источник данных: оператор фискальных данных, система, файл.</summary>
    public string SourceName { get; set; } = string.Empty;

    /// <summary>Начало периода чеков в пакете (по данным файла).</summary>
    public DateTime? PeriodFrom { get; set; }

    /// <summary>Конец периода чеков в пакете.</summary>
    public DateTime? PeriodTo { get; set; }

    /// <summary>Всего записей (строк) в файле.</summary>
    public int TotalRecords { get; set; }

    /// <summary>Успешно импортировано чеков.</summary>
    public int ImportedRecords { get; set; }

    /// <summary>Отклонено записей (не прошли разбор/проверку).</summary>
    public int RejectedRecords { get; set; }

    /// <summary>Итоговый статус обработки пакета.</summary>
    public PackageStatus Status { get; set; }

    /// <summary>Описание ошибок разбора (по строкам файла).</summary>
    public string? ErrorMessage { get; set; }

    /// <summary>Произвольный комментарий к пакету.</summary>
    public string? Comment { get; set; }

    /// <summary>Чеки, импортированные из этого пакета.</summary>
    public List<Receipt> Receipts { get; set; } = new();

    [NotMapped]
    public string StatusText => DisplayText.PackageStatus(Status);

    [NotMapped]
    public string FormatText => Format switch
    {
        FileFormat.Csv => "CSV",
        FileFormat.Xml => "XML",
        FileFormat.Xlsx => "XLSX",
        _ => Format.ToString()
    };

    [NotMapped]
    public string SizeText => FileSizeBytes < 1024
        ? $"{FileSizeBytes} Б"
        : $"{(FileSizeBytes / 1024.0).ToString("N1", DisplayText.Culture)} КБ";

    [NotMapped]
    public string PeriodText
    {
        get
        {
            if (PeriodFrom is null && PeriodTo is null)
            {
                return "—";
            }

            var from = PeriodFrom?.ToString("dd.MM.yyyy", DisplayText.Culture) ?? "…";
            var to = PeriodTo?.ToString("dd.MM.yyyy", DisplayText.Culture) ?? "…";
            return $"{from} — {to}";
        }
    }

    [NotMapped]
    public string ImportedAtText => ImportedAt.ToString("dd.MM.yyyy HH:mm", DisplayText.Culture);

    [NotMapped]
    public string ShortHash => FileHash.Length > 16 ? FileHash[..16] + "…" : FileHash;

    [NotMapped]
    public string RecordsText => $"{ImportedRecords} / {TotalRecords}";

    [NotMapped]
    public string RejectedText => RejectedRecords == 0 ? "—" : RejectedRecords.ToString();

    [NotMapped]
    public bool HasErrors => RejectedRecords > 0 || Status == PackageStatus.Failed;
}

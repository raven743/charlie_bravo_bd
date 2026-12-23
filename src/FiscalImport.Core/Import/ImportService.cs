using System.Security.Cryptography;
using System.Text;
using FiscalImport.Core.Data;
using FiscalImport.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace FiscalImport.Core.Import;

/// <summary>
/// Импорт файла чеков: проверка дубля по SHA-256, разбор, проверка записей
/// и атомарное сохранение пакета → чеков → исходных реквизитов.
/// </summary>
public sealed class ImportService
{
    private const long MaxFileSizeBytes = 100L * 1024 * 1024;

    private readonly IDbContextFactory<FiscalDbContext> _factory;

    public ImportService(IDbContextFactory<FiscalDbContext> factory)
    {
        _factory = factory;
    }

    /// <summary>Импорт в фоновом потоке (без блокировки UI).</summary>
    public Task<ImportResult> ImportFileAsync(string path, CancellationToken cancellationToken = default)
    {
        return Task.Run(() => ImportFile(path, cancellationToken), cancellationToken);
    }

    /// <summary>Синхронный импорт файла.</summary>
    public ImportResult ImportFile(string path, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return ImportResult.Failed(Path.GetFileName(path ?? string.Empty), "Файл не найден.");
        }

        var fileInfo = new FileInfo(path);
        if (fileInfo.Length == 0)
        {
            return ImportResult.Failed(fileInfo.Name, "Файл пуст.");
        }

        if (fileInfo.Length > MaxFileSizeBytes)
        {
            return ImportResult.Failed(fileInfo.Name, $"Размер файла превышает {MaxFileSizeBytes / (1024 * 1024)} МБ.");
        }

        FileFormat format;
        try
        {
            format = DetectFormat(path);
        }
        catch (Exception ex)
        {
            return ImportResult.Failed(fileInfo.Name, $"Не удалось определить формат файла: {ex.Message}");
        }

        var hash = ComputeFileHash(path);

        using var db = _factory.CreateDbContext();

        var existing = db.Packages.AsNoTracking().FirstOrDefault(p => p.FileHash == hash);
        if (existing is not null)
        {
            return ImportResult.Duplicate(existing);
        }

        ParsedFile parsed;
        try
        {
            parsed = ReceiptFileParser.Parse(path, format);
        }
        catch (Exception ex)
        {
            var failedPackage = CreatePackage(fileInfo, format, hash, parsed: null);
            failedPackage.Status = PackageStatus.Failed;
            failedPackage.SourceName = DefaultSourceName(format);
            failedPackage.ErrorMessage = Truncate(ex.Message, 4000);

            db.Packages.Add(failedPackage);
            db.SaveChanges();

            return ImportResult.Failed(fileInfo.Name, $"Файл не разобран: {ex.Message}", failedPackage.Id);
        }

        cancellationToken.ThrowIfCancellationRequested();

        var package = CreatePackage(fileInfo, format, hash, parsed);
        var receipts = new List<Receipt>();
        var errors = new List<string>();

        foreach (var row in parsed.Rows)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var receipt = ReceiptMapper.Map(row, fileInfo.Name, out var error);
            if (receipt is null)
            {
                errors.Add($"Строка {row.SourceLine}: {error}");
                continue;
            }

            receipts.Add(receipt);
        }

        package.TotalRecords = parsed.Rows.Count;
        package.ImportedRecords = receipts.Count;
        package.RejectedRecords = parsed.Rows.Count - receipts.Count;
        package.PeriodFrom = parsed.PeriodFrom ?? receipts.MinBy(r => r.SettlementDate)?.SettlementDate.Date;
        package.PeriodTo = parsed.PeriodTo ?? receipts.MaxBy(r => r.SettlementDate)?.SettlementDate.Date;

        package.Status = receipts.Count == 0
            ? PackageStatus.Failed
            : package.RejectedRecords == 0
                ? PackageStatus.Processed
                : PackageStatus.PartiallyProcessed;

        if (errors.Count > 0)
        {
            var shown = errors.Take(20).ToList();
            var summary = string.Join(Environment.NewLine, shown);
            if (errors.Count > shown.Count)
            {
                summary += Environment.NewLine + $"… и ещё {errors.Count - shown.Count}";
            }

            package.ErrorMessage = Truncate(summary, 4000);
        }

        package.Receipts = receipts;
        db.Packages.Add(package);
        db.SaveChanges();

        var message = package.Status switch
        {
            PackageStatus.Processed => $"Импортировано чеков: {package.ImportedRecords} из {package.TotalRecords}.",
            PackageStatus.PartiallyProcessed =>
                $"Импортировано чеков: {package.ImportedRecords} из {package.TotalRecords}, отклонено: {package.RejectedRecords}.",
            _ => $"Ни одна запись не импортирована (отклонено: {package.RejectedRecords})."
        };

        return new ImportResult
        {
            Success = package.Status != PackageStatus.Failed,
            PackageId = package.Id,
            FileName = fileInfo.Name,
            TotalRecords = package.TotalRecords,
            ImportedRecords = package.ImportedRecords,
            RejectedRecords = package.RejectedRecords,
            Status = package.Status,
            Message = message,
            Errors = errors
        };
    }

    private static ImportPackage CreatePackage(FileInfo fileInfo, FileFormat format, string hash, ParsedFile? parsed)
    {
        return new ImportPackage
        {
            FileName = fileInfo.Name,
            Format = format,
            FileSizeBytes = fileInfo.Length,
            FileHash = hash,
            ImportedAt = DateTime.Now,
            SourceName = parsed?.SourceName ?? DefaultSourceName(format),
            PeriodFrom = parsed?.PeriodFrom,
            PeriodTo = parsed?.PeriodTo,
            Status = PackageStatus.Processing
        };
    }

    private static string DefaultSourceName(FileFormat format) => format switch
    {
        FileFormat.Csv => "CSV-файл",
        FileFormat.Xlsx => "XLSX-файл",
        _ => "XML-файл"
    };

    private static FileFormat DetectFormat(string path)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension == ".xml")
        {
            return FileFormat.Xml;
        }

        if (extension is ".xlsx" or ".xlsm")
        {
            return FileFormat.Xlsx;
        }

        if (extension is ".csv" or ".txt")
        {
            return FileFormat.Csv;
        }

        // Неизвестное расширение — определяем по первому значимому символу.
        using var reader = new StreamReader(path, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        int symbol;
        while ((symbol = reader.Read()) >= 0)
        {
            if (char.IsWhiteSpace((char)symbol))
            {
                continue;
            }

            return symbol == '<' ? FileFormat.Xml : FileFormat.Csv;
        }

        throw new FormatException("файл не содержит данных");
    }

    private static string ComputeFileHash(string path)
    {
        using var stream = File.OpenRead(path);
        var hash = SHA256.HashData(stream);
        return Convert.ToHexString(hash);
    }

    private static string Truncate(string value, int maxLength)
    {
        return value.Length <= maxLength ? value : value[..maxLength];
    }
}

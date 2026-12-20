using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using CheckControl.Core.Data;
using CheckControl.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace CheckControl.Core.Import;

/// <summary>
/// Импорт файла чеков: проверка дубля файла по SHA-256, разбор, проверка записей,
/// отсев повторных чеков по уникальному идентификатору и атомарное сохранение
/// пакета → чеков → исходных реквизитов → журнала строк.
/// </summary>
public sealed class ImportService
{
    private const long MaxFileSizeBytes = 100L * 1024 * 1024;

    private readonly IDbContextFactory<CheckControlDbContext> _factory;

    public ImportService(IDbContextFactory<CheckControlDbContext> factory)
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
            // Дубль целого файла: ничего не импортируем, показываем, где он уже загружен.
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
            failedPackage.SourceName = SourceNameFor(format);
            failedPackage.ErrorMessage = Truncate(ex.Message, 4000);

            var failedImportLog = new ImportLog
            {
                EventTime = DateTime.Now,
                Level = ImportLogLevel.Error,
                Stage = ImportStage.Parse,
                OperatorUser = Environment.UserName,
                Summary = Truncate($"Файл не разобран: {ex.Message}", 1000)
            };

            var failedRowLog = new RowLog
            {
                SourceLine = 0,
                Status = RowStatus.Error,
                IssueType = RowIssueType.FileParseError,
                Message = ex.Message,
                SourceFile = fileInfo.Name
            };

            failedPackage.ImportLogs.Add(failedImportLog);
            failedPackage.RowLogs.Add(failedRowLog);
            failedImportLog.RowLogs.Add(failedRowLog);

            db.Packages.Add(failedPackage);
            db.SaveChanges();

            return ImportResult.Failed(fileInfo.Name, $"Файл не разобран: {ex.Message}", failedPackage.Id);
        }

        cancellationToken.ThrowIfCancellationRequested();

        var package = CreatePackage(fileInfo, format, hash, parsed);
        var receipts = new List<Receipt>();
        var rowLogs = new List<RowLog>();
        var errors = new List<string>();

        // Уже импортированные чеки: UID → номер пакета (для сообщения о повторе).
        var existingUids = db.Receipts.AsNoTracking()
            .Select(r => new { r.CheckUid, r.ImportPackageId })
            .ToDictionary(r => r.CheckUid, r => r.ImportPackageId, StringComparer.OrdinalIgnoreCase);

        // Возможные дубли по паре ФН + ФД (у одного чека может отличаться ФПД).
        var existingFdKeys = db.Receipts.AsNoTracking()
            .Select(r => new { r.FiscalDriveNumber, r.FiscalDocumentNumber, r.ImportPackageId })
            .ToList()
            .GroupBy(r => FdKey(r.FiscalDriveNumber, r.FiscalDocumentNumber), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().ImportPackageId, StringComparer.OrdinalIgnoreCase);

        // Чеки, встретившиеся в текущем файле: UID → номер строки.
        var batchUids = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var batchFdKeys = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        var success = 0;
        var warning = 0;
        var error = 0;
        var duplicate = 0;

        foreach (var row in parsed.Rows)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var receipt = ReceiptMapper.Map(row, fileInfo.Name, out var rowError);
            if (receipt is null)
            {
                // Некорректная строка: обязательные поля отсутствуют или значения не разобраны.
                error++;
                var reason = rowError ?? "строка не разобрана";
                errors.Add($"Строка {row.SourceLine}: {reason}");
                rowLogs.Add(new RowLog
                {
                    SourceLine = row.SourceLine,
                    RawSnippet = BuildSnippet(row),
                    Status = RowStatus.Error,
                    IssueType = RowIssueType.InvalidRow,
                    Message = reason,
                    SourceFile = fileInfo.Name
                });
                continue;
            }

            // Механизм выявления повторного импорта: уникальный идентификатор чека.
            if (existingUids.TryGetValue(receipt.CheckUid, out var existingPackageId))
            {
                duplicate++;
                rowLogs.Add(new RowLog
                {
                    SourceLine = row.SourceLine,
                    RawSnippet = BuildSnippet(row),
                    Status = RowStatus.Warning,
                    IssueType = RowIssueType.DuplicateImported,
                    Message = $"повторный импорт: чек уже есть в базе (пакет №{existingPackageId}, ID {ShortUid(receipt.CheckUid)})",
                    CheckUid = receipt.CheckUid,
                    SourceFile = fileInfo.Name
                });
                continue;
            }

            if (batchUids.TryGetValue(receipt.CheckUid, out var firstLine))
            {
                duplicate++;
                rowLogs.Add(new RowLog
                {
                    SourceLine = row.SourceLine,
                    RawSnippet = BuildSnippet(row),
                    Status = RowStatus.Warning,
                    IssueType = RowIssueType.DuplicateInFile,
                    Message = $"дубль в файле: чек уже встречался в строке {firstLine} (ID {ShortUid(receipt.CheckUid)})",
                    CheckUid = receipt.CheckUid,
                    SourceFile = fileInfo.Name
                });
                continue;
            }

            batchUids[receipt.CheckUid] = row.SourceLine;

            var notes = new List<string>();
            if (!string.IsNullOrWhiteSpace(receipt.ValidationMessage))
            {
                notes.Add(receipt.ValidationMessage);
            }

            // Тот же ФН + ФД, но другой UID — вероятен дубль с отличающимися реквизитами.
            var fdKey = FdKey(receipt.FiscalDriveNumber, receipt.FiscalDocumentNumber);
            if (existingFdKeys.TryGetValue(fdKey, out var fdPackageId))
            {
                notes.Add($"возможный дубль: чек с ФД {receipt.FiscalDocumentNumber} уже есть в базе (пакет №{fdPackageId}), отличается ФПД или сумма");
            }
            else if (batchFdKeys.TryGetValue(fdKey, out var fdLine))
            {
                notes.Add($"возможный дубль: чек с ФД {receipt.FiscalDocumentNumber} уже встречался в строке {fdLine}, отличается ФПД или сумма");
            }

            batchFdKeys[fdKey] = row.SourceLine;

            if (notes.Count > 0)
            {
                warning++;
                rowLogs.Add(new RowLog
                {
                    SourceLine = row.SourceLine,
                    RawSnippet = BuildSnippet(row),
                    Status = RowStatus.Warning,
                    IssueType = RowIssueType.ValidationWarning,
                    Message = string.Join("; ", notes),
                    CheckUid = receipt.CheckUid,
                    SourceFile = fileInfo.Name
                });
            }
            else
            {
                success++;
                rowLogs.Add(new RowLog
                {
                    SourceLine = row.SourceLine,
                    RawSnippet = BuildSnippet(row),
                    Status = RowStatus.Success,
                    IssueType = RowIssueType.None,
                    Message = "чек принят",
                    CheckUid = receipt.CheckUid,
                    SourceFile = fileInfo.Name
                });
            }

            receipts.Add(receipt);
        }

        package.TotalRecords = parsed.Rows.Count;
        package.ImportedRecords = receipts.Count;
        package.RejectedRecords = error;
        package.SuccessRecords = success;
        package.WarningRecords = warning;
        package.ErrorRecords = error;
        package.DuplicateRecords = duplicate;
        package.PeriodFrom = parsed.PeriodFrom ?? receipts.MinBy(r => r.SettlementDate)?.SettlementDate.Date;
        package.PeriodTo = parsed.PeriodTo ?? receipts.MaxBy(r => r.SettlementDate)?.SettlementDate.Date;

        package.Status = receipts.Count == 0 && error > 0
            ? PackageStatus.Failed
            : error > 0
                ? PackageStatus.PartiallyProcessed
                : PackageStatus.Processed;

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

        var message = package.Status switch
        {
            PackageStatus.Processed =>
                $"Обработано строк: {package.TotalRecords}. Принято чеков: {package.ImportedRecords} " +
                $"(с замечаниями: {warning}), повторов: {duplicate}.",
            PackageStatus.PartiallyProcessed =>
                $"Обработано строк: {package.TotalRecords}. Принято: {package.ImportedRecords}, " +
                $"ошибок: {error}, с замечаниями: {warning}, повторов: {duplicate}.",
            _ =>
                $"Ни одна запись не импортирована (ошибок: {error}, повторов: {duplicate})."
        };

        var importLog = new ImportLog
        {
            EventTime = DateTime.Now,
            Level = error > 0
                ? ImportLogLevel.Error
                : warning > 0 || duplicate > 0
                    ? ImportLogLevel.Warning
                    : ImportLogLevel.Info,
            Stage = ImportStage.Save,
            OperatorUser = Environment.UserName,
            Summary = Truncate(message, 1000)
        };

        package.Receipts = receipts;
        package.RowLogs = rowLogs;
        package.ImportLogs.Add(importLog);
        importLog.RowLogs.AddRange(rowLogs);

        db.Packages.Add(package);
        db.SaveChanges();

        return new ImportResult
        {
            Success = package.Status != PackageStatus.Failed,
            PackageId = package.Id,
            FileName = fileInfo.Name,
            TotalRecords = package.TotalRecords,
            ImportedRecords = package.ImportedRecords,
            RejectedRecords = package.RejectedRecords,
            WarningRecords = package.WarningRecords,
            DuplicateRecords = package.DuplicateRecords,
            Status = package.Status,
            Message = message,
            Errors = errors
        };
    }

    private static string FdKey(string fiscalDriveNumber, long fiscalDocumentNumber)
    {
        return fiscalDriveNumber + "|" + fiscalDocumentNumber.ToString(CultureInfo.InvariantCulture);
    }

    private static string ShortUid(string uid) => uid.Length > 12 ? uid[..12] : uid;

    /// <summary>Краткий фрагмент исходной строки для поля row_logs.raw_snippet.</summary>
    private static string BuildSnippet(ParsedRow row)
    {
        var text = string.Join("; ", row.Fields.Take(8).Select(f => $"{f.Name}={f.Value}"));
        return Truncate(text, 1000);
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
            SourceName = parsed?.SourceName ?? SourceNameFor(format),
            PeriodFrom = parsed?.PeriodFrom,
            PeriodTo = parsed?.PeriodTo,
            Status = PackageStatus.Processing
        };
    }

    private static string SourceNameFor(FileFormat format) => format switch
    {
        FileFormat.Csv => "CSV-файл",
        FileFormat.Xml => "XML-файл",
        FileFormat.Xlsx => "XLSX-файл",
        _ => "Файл"
    };

    private static FileFormat DetectFormat(string path)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension == ".xlsx")
        {
            return FileFormat.Xlsx;
        }

        if (extension == ".xml")
        {
            return FileFormat.Xml;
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

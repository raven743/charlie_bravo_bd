using DataVault.Core.Data;
using DataVault.Core.Models;
using DataVault.Core.Recognition;
using Microsoft.EntityFrameworkCore;

namespace DataVault.Core.Storage;

/// <summary>
/// Сохранение корректно распознанных данных в локальную БД и чтение накопленной истории.
/// Записи, не прошедшие политику приёма, не сохраняются: причины фиксируются
/// в замечаниях пакета, чтобы результат импорта оставался полностью объяснимым.
/// </summary>
public sealed class DataVaultService
{
    private readonly IDbContextFactory<DataVaultDbContext> _factory;
    private readonly RecordAcceptancePolicy _policy;

    public DataVaultService(
        IDbContextFactory<DataVaultDbContext> factory,
        RecordAcceptancePolicy? policy = null)
    {
        _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        _policy = policy ?? RecordAcceptancePolicy.Default;
    }

    /// <summary>
    /// Проверяет пакет без записи в БД: какие записи будут сохранены,
    /// какие отклонены и какие окажутся дубликатами.
    /// </summary>
    public RecognitionBatchResult PreviewBatch(RecognitionBatchInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        using var db = _factory.CreateDbContext();
        var evaluation = Evaluate(db, input);
        return ToResult(evaluation, savedBatchId: null);
    }

    /// <summary>
    /// Проверяет пакет и сохраняет корректные записи в локальную БД.
    /// Пакет сохраняется всегда (даже если все записи отклонены) — для истории импорта.
    /// </summary>
    public RecognitionBatchResult SaveBatch(RecognitionBatchInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        using var db = _factory.CreateDbContext();
        var evaluation = Evaluate(db, input);

        db.Batches.Add(evaluation.Batch);
        db.SaveChanges();

        return ToResult(evaluation, evaluation.Batch.Id);
    }

    /// <summary>История пакетов распознавания, сначала новые.</summary>
    public IReadOnlyList<RecognitionBatch> GetBatches()
    {
        using var db = _factory.CreateDbContext();
        return db.Batches
            .AsNoTracking()
            .OrderByDescending(b => b.RecognizedAt)
            .ThenByDescending(b => b.Id)
            .ToList();
    }

    /// <summary>
    /// Сохранённые записи, сначала новые. Поиск выполняется по ФД, ФПД, ФН, ККТ, ИНН,
    /// покупателю, операции, источнику и суммам без учёта регистра.
    /// </summary>
    public IReadOnlyList<RecognizedRecord> GetRecords(string? search = null)
    {
        using var db = _factory.CreateDbContext();
        var items = db.Records
            .AsNoTracking()
            .Include(r => r.Batch)
            .OrderByDescending(r => r.SavedAt)
            .ThenByDescending(r => r.Id)
            .ToList();

        var query = search?.Trim();
        if (string.IsNullOrEmpty(query))
        {
            return items;
        }

        return items.Where(r => Matches(r, query)).ToList();
    }

    /// <summary>Замечания пакета в порядке добавления.</summary>
    public IReadOnlyList<RecognitionIssue> GetIssues(int batchId)
    {
        using var db = _factory.CreateDbContext();
        return db.Issues
            .AsNoTracking()
            .Where(i => i.BatchId == batchId)
            .OrderBy(i => i.SortOrder)
            .ThenBy(i => i.Id)
            .ToList();
    }

    /// <summary>Удаляет пакет вместе с сохранёнными записями и замечаниями.</summary>
    public bool DeleteBatch(int batchId)
    {
        using var db = _factory.CreateDbContext();
        using var transaction = db.Database.BeginTransaction();

        db.Issues.Where(i => i.BatchId == batchId).ExecuteDelete();
        db.Records.Where(r => r.BatchId == batchId).ExecuteDelete();
        var deleted = db.Batches.Where(b => b.Id == batchId).ExecuteDelete();

        transaction.Commit();
        return deleted > 0;
    }

    /// <summary>Очищает историю импорта: пакеты, записи и замечания.</summary>
    public int ClearAll()
    {
        using var db = _factory.CreateDbContext();
        using var transaction = db.Database.BeginTransaction();

        var records = db.Records.ExecuteDelete();
        db.Issues.ExecuteDelete();
        db.Batches.ExecuteDelete();

        transaction.Commit();
        return records;
    }

    /// <summary>Сводные показатели для шапки компонента.</summary>
    public DataVaultStats GetStats()
    {
        using var db = _factory.CreateDbContext();
        var totals = db.Records.AsNoTracking().Select(r => r.Total).ToList();

        return new DataVaultStats
        {
            BatchesCount = db.Batches.Count(),
            RecordsCount = totals.Count,
            RejectedRecords = db.Batches.Sum(b => (int?)b.RejectedRecords) ?? 0,
            DuplicateRecords = db.Batches.Sum(b => (int?)b.DuplicateRecords) ?? 0,
            TotalSum = totals.Sum()
        };
    }

    private BatchEvaluation Evaluate(DataVaultDbContext db, RecognitionBatchInput input)
    {
        var batch = new RecognitionBatch
        {
            SourceName = Truncate(input.SourceName, 260) is { Length: > 0 } name ? name : "Без имени",
            SourcePath = Truncate(input.SourcePath, 500),
            Format = input.Format,
            RecognizedAt = input.RecognizedAt == default ? DateTime.Now : input.RecognizedAt,
            ImportedAt = DateTime.Now,
            RecognizerName = Truncate(input.RecognizerName, 200),
            RecognizerVersion = Truncate(input.RecognizerVersion, 50),
            Comment = Truncate(input.Comment, 1000),
            SourceHash = Truncate(input.SourceHash, 64)
        };

        var issues = new List<RecognitionIssue>();
        var sortOrder = 0;
        var outcomes = new List<(RecognitionDraft Draft, int Number, RecordValidationOutcome Outcome)>();

        var effectivePolicy = input.RequireInn == false && _policy.RequireInn
            ? _policy.WithRequireInn(false)
            : _policy;

        for (var index = 0; index < input.Records.Count; index++)
        {
            var draft = input.Records[index] ?? new RecognitionDraft();
            var number = draft.RecordNumber > 0 ? draft.RecordNumber : index + 1;
            outcomes.Add((draft, number, RecognizedRecordValidator.Validate(draft, number, effectivePolicy)));
        }

        var existingKeys = LoadExistingKeys(db, outcomes);

        var accepted = 0;
        var rejected = 0;
        var duplicates = 0;
        var seenKeys = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (draft, number, outcome) in outcomes)
        {
            foreach (var issue in outcome.Issues)
            {
                issues.Add(CreateIssue(issue, number, sortOrder++));
            }

            if (!outcome.IsAccepted)
            {
                rejected++;
                continue;
            }

            var record = outcome.Record!;
            var key = outcome.DuplicateKey!;

            if (existingKeys.Contains(key))
            {
                duplicates++;
                issues.Add(CreateIssue(
                    new ValidationIssueDraft(
                        RecognitionIssueSeverity.Warning,
                        RecognitionIssueScope.Record,
                        "DUPLICATE_RECORD",
                        "Фискальный документ",
                        record.FiscalIdentityText,
                        "Документ с таким ФН, номером ФД и ФПД уже сохранён в локальной БД; запись пропущена."),
                    number,
                    sortOrder++));
                continue;
            }

            if (!seenKeys.Add(key))
            {
                duplicates++;
                issues.Add(CreateIssue(
                    new ValidationIssueDraft(
                        RecognitionIssueSeverity.Warning,
                        RecognitionIssueScope.Record,
                        "DUPLICATE_IN_BATCH",
                        "Фискальный документ",
                        record.FiscalIdentityText,
                        "В пакете повторяется тот же фискальный документ; сохранена только первая запись."),
                    number,
                    sortOrder++));
                continue;
            }

            batch.Records.Add(record);
            accepted++;
        }

        if (input.Records.Count == 0)
        {
            issues.Add(CreateIssue(
                new ValidationIssueDraft(
                    RecognitionIssueSeverity.Error,
                    RecognitionIssueScope.Batch,
                    "BATCH_EMPTY",
                    null,
                    null,
                    "В результате распознавания нет ни одной записи."),
                null,
                sortOrder));
        }

        batch.TotalRecords = input.Records.Count;
        batch.AcceptedRecords = accepted;
        batch.RejectedRecords = rejected;
        batch.DuplicateRecords = duplicates;
        batch.Status = ResolveStatus(input.Records.Count, accepted, rejected, duplicates);
        batch.Issues = issues;

        return new BatchEvaluation(batch);
    }

    private static HashSet<string> LoadExistingKeys(
        DataVaultDbContext db,
        List<(RecognitionDraft Draft, int Number, RecordValidationOutcome Outcome)> outcomes)
    {
        var driveNumbers = outcomes
            .Where(o => o.Outcome.IsAccepted)
            .Select(o => o.Outcome.Record!.FiscalDriveNumber)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (driveNumbers.Count == 0)
        {
            return new HashSet<string>(StringComparer.Ordinal);
        }

        return db.Records
            .AsNoTracking()
            .Where(r => driveNumbers.Contains(r.FiscalDriveNumber))
            .Select(r => new { r.FiscalDriveNumber, r.DocumentNumber, r.FiscalSign })
            .ToList()
            .Select(r => $"{r.FiscalDriveNumber}|{r.DocumentNumber}|{r.FiscalSign}")
            .ToHashSet(StringComparer.Ordinal);
    }

    private static RecognitionBatchStatus ResolveStatus(int total, int accepted, int rejected, int duplicates)
    {
        if (total == 0 || (accepted == 0 && (rejected > 0 || duplicates > 0)))
        {
            return RecognitionBatchStatus.Rejected;
        }

        return rejected == 0 && duplicates == 0
            ? RecognitionBatchStatus.Saved
            : RecognitionBatchStatus.PartiallySaved;
    }

    private static RecognitionIssue CreateIssue(
        ValidationIssueDraft draft,
        int? recordNumber,
        int sortOrder) => new()
    {
        Severity = draft.Severity,
        Scope = draft.Scope,
        Code = draft.Code,
        RecordNumber = recordNumber,
        FieldName = Truncate(draft.FieldName, 100),
        Value = Truncate(draft.Value, 500),
        Message = Truncate(draft.Message, 2000) ?? string.Empty,
        SortOrder = sortOrder
    };

    private static RecognitionBatchResult ToResult(BatchEvaluation evaluation, int? savedBatchId) => new()
    {
        BatchId = savedBatchId,
        SourceName = evaluation.Batch.SourceName,
        TotalRecords = evaluation.Batch.TotalRecords,
        AcceptedRecords = evaluation.Batch.AcceptedRecords,
        RejectedRecords = evaluation.Batch.RejectedRecords,
        DuplicateRecords = evaluation.Batch.DuplicateRecords,
        Status = evaluation.Batch.Status,
        Issues = evaluation.Batch.Issues
    };

    private static bool Matches(RecognizedRecord record, string query)
    {
        static bool Contains(string? value, string text) =>
            value is not null && value.Contains(text, StringComparison.OrdinalIgnoreCase);

        return Contains(record.DocumentNumber.ToString(), query)
               || Contains(record.FiscalSign, query)
               || Contains(record.FiscalDriveNumber, query)
               || Contains(record.KktRegNumber, query)
               || Contains(record.Inn, query)
               || Contains(record.BuyerName, query)
               || Contains(record.OperationType, query)
               || Contains(record.OperationText, query)
               || Contains(record.TaxSystem, query)
               || Contains(record.ReceiptDateText, query)
               || Contains(record.TotalText, query)
               || Contains(record.ConfidenceText, query)
               || Contains(record.Batch?.SourceName, query);
    }

    private static string? Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }

    private sealed record BatchEvaluation(RecognitionBatch Batch);
}

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Data;
using DataVault.App.Infrastructure;
using DataVault.App.Services;
using DataVault.Core.Data;
using DataVault.Core.Demo;
using DataVault.Core.Models;
using DataVault.Core.Recognition;
using DataVault.Core.Storage;
using Microsoft.EntityFrameworkCore;

namespace DataVault.App.ViewModels;

/// <summary>
/// ViewModel компонента сохранения корректно распознанных данных: сохранённые записи,
/// история пакетов, замечания отклонённых записей и схема БД. Не зависит от
/// <see cref="System.Windows.Application"/> и может создаваться хост-приложением
/// (CheckControl) через <c>DataVaultBootstrapper</c> или напрямую с собственными
/// <c>IDbContextFactory&lt;DataVaultDbContext&gt;</c> и <c>IDataVaultDialogService</c>.
/// </summary>
public sealed class DataVaultViewModel : DataVaultObservableObject
{
    private readonly IDbContextFactory<DataVaultDbContext> _factory;
    private readonly IDataVaultDialogService _dialogs;
    private readonly DataVaultService _service;
    private readonly DemoRecognitionGenerator _demoGenerator;
    private readonly string _samplesDirectory;

    private RecognizedRecord? _selectedRecord;
    private RecognitionBatch? _selectedBatch;
    private string _searchText = string.Empty;
    private string _statusMessage = "Готово";
    private bool _isBusy;
    private int _visibleRecordsCount;

    private int _batchesCount;
    private int _recordsCount;
    private int _rejectedRecordsCount;
    private int _duplicateRecordsCount;
    private decimal _totalSum;

    public DataVaultViewModel(
        IDbContextFactory<DataVaultDbContext> factory,
        IDataVaultDialogService dialogs,
        string dbPath,
        string samplesDirectory,
        string demoDirectory,
        RecordAcceptancePolicy? policy = null)
    {
        _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        DbPath = dbPath;
        _samplesDirectory = samplesDirectory;

        _service = new DataVaultService(factory, policy);
        _demoGenerator = new DemoRecognitionGenerator(factory, demoDirectory, policy);

        RecordsView = CollectionViewSource.GetDefaultView(Records);
        RecordsView.Filter = FilterRecord;

        ImportCommand = new DataVaultAsyncRelayCommand(ImportFromDialogAsync);
        AddDemoCommand = new DataVaultAsyncRelayCommand(AddDemoAsync);
        RefreshCommand = new DataVaultRelayCommand(RefreshFromUi);
        DeleteBatchCommand = new DataVaultRelayCommand(DeleteSelectedBatch, () => SelectedBatch is not null);
        ClearAllCommand = new DataVaultRelayCommand(ClearAll);
        OpenDbFolderCommand = new DataVaultRelayCommand(OpenDbFolder);
        ClearSearchCommand = new DataVaultRelayCommand(ClearSearch);

        BuildSchema();
        RefreshAll();
    }

    // ---------- Коллекции ----------

    /// <summary>Сохранённые корректно распознанные записи (все, из БД, сначала новые).</summary>
    public ObservableCollection<RecognizedRecord> Records { get; } = new();

    /// <summary>Представление записей с поиском по реквизитам.</summary>
    public ICollectionView RecordsView { get; }

    /// <summary>История пакетов распознавания.</summary>
    public ObservableCollection<RecognitionBatch> Batches { get; } = new();

    /// <summary>Замечания выбранного пакета.</summary>
    public ObservableCollection<RecognitionIssue> Issues { get; } = new();

    /// <summary>Дерево таблиц БД, построенное по метаданным EF Core.</summary>
    public ObservableCollection<DataVaultSchemaTableNode> SchemaTables { get; } = new();

    // ---------- Команды ----------

    public DataVaultAsyncRelayCommand ImportCommand { get; }

    public DataVaultAsyncRelayCommand AddDemoCommand { get; }

    public DataVaultRelayCommand RefreshCommand { get; }

    public DataVaultRelayCommand DeleteBatchCommand { get; }

    public DataVaultRelayCommand ClearAllCommand { get; }

    public DataVaultRelayCommand OpenDbFolderCommand { get; }

    public DataVaultRelayCommand ClearSearchCommand { get; }

    // ---------- Свойства ----------

    public string DbPath { get; }

    public string StatusMessage
    {
        get => _statusMessage;
        set => Set(ref _statusMessage, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        set => Set(ref _isBusy, value);
    }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (!Set(ref _searchText, value))
            {
                return;
            }

            RefreshRecordsView();
        }
    }

    public int VisibleRecordsCount
    {
        get => _visibleRecordsCount;
        private set
        {
            if (Set(ref _visibleRecordsCount, value))
            {
                OnPropertyChanged(nameof(IsRecordsEmpty));
            }
        }
    }

    public bool IsRecordsEmpty => VisibleRecordsCount == 0;

    public string RecordsEmptyTitle => Records.Count == 0 ? "Записей пока нет" : "Ничего не найдено";

    public string RecordsEmptyHint => Records.Count == 0
        ? "Записи появятся автоматически после импорта файла на вкладке «Импорт и обработка»."
        : "Измените поисковый запрос или очистите его.";

    public bool IsBatchesEmpty => Batches.Count == 0;

    public bool IsIssuesEmpty => Issues.Count == 0;

    public bool HasSelectedRecord => SelectedRecord is not null;

    public bool HasSelectedBatch => SelectedBatch is not null;

    public string SelectedBatchHeader => SelectedBatch is null
        ? "Пакет не выбран"
        : $"Пакет №{SelectedBatch.Id} · {SelectedBatch.SourceName}";

    public string IssuesHeader => SelectedBatch is null
        ? "Замечания пакета"
        : $"Замечания пакета №{SelectedBatch.Id} · {SelectedBatch.SourceName}";

    public int IssuesCount => Issues.Count;

    public int BatchesCount => _batchesCount;

    public int RecordsCount => _recordsCount;

    public int RejectedRecordsCount => _rejectedRecordsCount;

    public int DuplicateRecordsCount => _duplicateRecordsCount;

    public string TotalSumText => RecognitionDisplay.Money(_totalSum) + " ₽";

    public RecognizedRecord? SelectedRecord
    {
        get => _selectedRecord;
        set
        {
            if (!Set(ref _selectedRecord, value))
            {
                return;
            }

            OnPropertyChanged(nameof(HasSelectedRecord));
        }
    }

    public RecognitionBatch? SelectedBatch
    {
        get => _selectedBatch;
        set
        {
            if (!Set(ref _selectedBatch, value))
            {
                return;
            }

            OnPropertyChanged(nameof(HasSelectedBatch));
            OnPropertyChanged(nameof(SelectedBatchHeader));
            DeleteBatchCommand.RaiseCanExecuteChanged();
            LoadIssues();
        }
    }

    // ---------- Загрузка данных ----------

    /// <summary>Перечитать данные из БД (используется кнопкой «Обновить» и хостом при переключении вкладок).</summary>
    public void RefreshAll()
    {
        ApplyStats(_service.GetStats());
        LoadRecords();
        LoadBatches();
    }

    private void ApplyStats(DataVaultStats stats)
    {
        _batchesCount = stats.BatchesCount;
        _recordsCount = stats.RecordsCount;
        _rejectedRecordsCount = stats.RejectedRecords;
        _duplicateRecordsCount = stats.DuplicateRecords;
        _totalSum = stats.TotalSum;

        OnPropertyChanged(nameof(BatchesCount));
        OnPropertyChanged(nameof(RecordsCount));
        OnPropertyChanged(nameof(RejectedRecordsCount));
        OnPropertyChanged(nameof(DuplicateRecordsCount));
        OnPropertyChanged(nameof(TotalSumText));
    }

    private void LoadRecords()
    {
        var selectedId = SelectedRecord?.Id;
        var items = _service.GetRecords();

        Records.Clear();
        foreach (var item in items)
        {
            Records.Add(item);
        }

        SelectedRecord = items.FirstOrDefault(r => r.Id == selectedId) ?? items.FirstOrDefault();
        RecordsView.Refresh();
        VisibleRecordsCount = RecordsView.Cast<object>().Count();

        OnPropertyChanged(nameof(IsRecordsEmpty));
        OnPropertyChanged(nameof(RecordsEmptyTitle));
        OnPropertyChanged(nameof(RecordsEmptyHint));
    }

    private void LoadBatches()
    {
        var selectedId = SelectedBatch?.Id;
        var items = _service.GetBatches();

        Batches.Clear();
        foreach (var item in items)
        {
            Batches.Add(item);
        }

        SelectedBatch = items.FirstOrDefault(b => b.Id == selectedId) ?? items.FirstOrDefault();

        OnPropertyChanged(nameof(IsBatchesEmpty));
        OnPropertyChanged(nameof(SelectedBatchHeader));
    }

    private void LoadIssues()
    {
        Issues.Clear();

        if (SelectedBatch is not null)
        {
            try
            {
                foreach (var issue in _service.GetIssues(SelectedBatch.Id))
                {
                    Issues.Add(issue);
                }
            }
            catch (Exception ex)
            {
                StatusMessage = "Не удалось загрузить замечания пакета: " + ex.Message;
            }
        }

        OnPropertyChanged(nameof(IssuesCount));
        OnPropertyChanged(nameof(IsIssuesEmpty));
        OnPropertyChanged(nameof(IssuesHeader));
    }

    private void RefreshRecordsView()
    {
        RecordsView.Refresh();
        VisibleRecordsCount = RecordsView.Cast<object>().Count();
        OnPropertyChanged(nameof(RecordsEmptyTitle));
        OnPropertyChanged(nameof(RecordsEmptyHint));
        ClearSearchCommand.RaiseCanExecuteChanged();
    }

    private bool FilterRecord(object item)
    {
        if (item is not RecognizedRecord record)
        {
            return false;
        }

        var query = SearchText.Trim();
        if (query.Length == 0)
        {
            return true;
        }

        static bool Contains(string? value, string text) =>
            value is not null && value.Contains(text, StringComparison.OrdinalIgnoreCase);

        return Contains(record.DocumentText, query)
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
               || Contains(record.SourceText, query);
    }

    // ---------- Действия ----------

    private async Task ImportFromDialogAsync()
    {
        var initialDirectory = Directory.Exists(_samplesDirectory) ? _samplesDirectory : null;
        var filter = "Результаты распознавания (*.json;*.csv)|*.json;*.csv|JSON (*.json)|*.json|CSV (*.csv)|*.csv|Все файлы (*.*)|*.*";

        var files = _dialogs.OpenFiles(
            "Импорт результатов распознавания",
            filter,
            initialDirectory);

        if (files.Length > 0)
        {
            await ImportFilesAsync(files);
        }
    }

    /// <summary>
    /// Импорт одного или нескольких файлов результатов распознавания
    /// (используется диалогом и перетаскиванием файлов в область компонента).
    /// Корректные записи сохраняются, остальные фиксируются в замечаниях пакета.
    /// </summary>
    public async Task ImportFilesAsync(IEnumerable<string> paths)
    {
        if (IsBusy)
        {
            return;
        }

        var files = paths
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (files.Count == 0)
        {
            return;
        }

        IsBusy = true;
        var results = new List<RecognitionBatchResult>();
        var failures = new List<(string File, string Error)>();

        try
        {
            foreach (var file in files)
            {
                StatusMessage = $"Импорт «{Path.GetFileName(file)}»…";

                try
                {
                    var batch = await Task.Run(() => RecognitionImportReader.ReadFile(file));
                    var result = await Task.Run(() => _service.SaveBatch(batch));
                    results.Add(result);
                }
                catch (Exception ex)
                {
                    failures.Add((file, ex.Message));
                }
            }

            RefreshAll();

            var lastSaved = results.LastOrDefault(r => r.BatchId.HasValue);
            if (lastSaved?.BatchId is int batchId)
            {
                SelectedBatch = Batches.FirstOrDefault(b => b.Id == batchId) ?? SelectedBatch;
            }

            var summary = BuildImportSummary(files.Count, results, failures);

            if (results.Count == 0)
            {
                _dialogs.ShowError("Импорт результатов", summary);
                StatusMessage = "Импорт не выполнен";
            }
            else
            {
                _dialogs.ShowInfo("Импорт результатов", summary);
                StatusMessage =
                    $"Импорт завершён: файлов {files.Count} · сохранено {results.Sum(r => r.AcceptedRecords)} · " +
                    $"отклонено {results.Sum(r => r.RejectedRecords)} · дубликатов {results.Sum(r => r.DuplicateRecords)}" +
                    (failures.Count > 0 ? $" · ошибок чтения {failures.Count}" : string.Empty);
            }
        }
        catch (Exception ex)
        {
            StatusMessage = "Ошибка импорта: " + ex.Message;
            _dialogs.ShowError("Ошибка импорта", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// Автоматический импорт файлов без диалогов (вызывается хостом с вкладки «Импорт и обработка»).
    /// </summary>
    public async Task<IReadOnlyList<RecognitionBatchResult>> ImportFilesSilentlyAsync(IEnumerable<string> paths)
    {
        var results = new List<RecognitionBatchResult>();
        var files = paths
            .Where(p => !string.IsNullOrWhiteSpace(p) && File.Exists(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (IsBusy || files.Count == 0)
        {
            return results;
        }

        IsBusy = true;
        try
        {
            foreach (var file in files)
            {
                StatusMessage = $"Импорт «{Path.GetFileName(file)}»…";
                try
                {
                    var batch = await Task.Run(() => RecognitionImportReader.ReadFile(file));
                    var result = await Task.Run(() => _service.SaveBatch(batch));
                    results.Add(result);
                }
                catch (Exception ex)
                {
                    StatusMessage = "Ошибка импорта: " + ex.Message;
                }
            }

            RefreshAll();
            var lastSaved = results.LastOrDefault(r => r.BatchId.HasValue);
            if (lastSaved?.BatchId is int batchId)
            {
                SelectedBatch = Batches.FirstOrDefault(b => b.Id == batchId) ?? SelectedBatch;
            }

            if (results.Count > 0)
            {
                StatusMessage =
                    $"Импорт завершён: файлов {results.Count} · сохранено {results.Sum(r => r.AcceptedRecords)} · " +
                    $"отклонено {results.Sum(r => r.RejectedRecords)} · дубликатов {results.Sum(r => r.DuplicateRecords)}";
            }
        }
        catch (Exception ex)
        {
            StatusMessage = "Ошибка импорта: " + ex.Message;
        }
        finally
        {
            IsBusy = false;
        }

        return results;
    }

    private async Task AddDemoAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        StatusMessage = "Формирование демонстрационного пакета…";

        try
        {
            var result = await Task.Run(() => _demoGenerator.GenerateRandom(Environment.TickCount));

            RefreshAll();
            if (result.BatchId is int batchId)
            {
                SelectedBatch = Batches.FirstOrDefault(b => b.Id == batchId) ?? SelectedBatch;
            }

            _dialogs.ShowInfo(
                "Демо-данные",
                FormatResult(result) + $"\n\nФайлы демонстрационных распознаваний: {_demoGenerator.DemoDirectory}");

            StatusMessage =
                $"Демо-пакет: сохранено {result.AcceptedRecords} из {result.TotalRecords}, " +
                $"отклонено {result.RejectedRecords}, дубликатов {result.DuplicateRecords}";
        }
        catch (Exception ex)
        {
            StatusMessage = "Ошибка генерации демо-данных: " + ex.Message;
            _dialogs.ShowError("Демо-данные", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void DeleteSelectedBatch()
    {
        var batch = SelectedBatch;
        if (batch is null)
        {
            return;
        }

        var confirmed = _dialogs.Confirm(
            "Удаление пакета",
            $"Удалить пакет №{batch.Id} «{batch.SourceName}» от {batch.RecognizedAtText}?\n\n" +
            $"Вместе с ним будут удалены сохранённые записи ({batch.AcceptedRecords}) и замечания ({batch.IssuesCount}). " +
            "Действие необратимо.");

        if (!confirmed)
        {
            return;
        }

        try
        {
            _service.DeleteBatch(batch.Id);
            SelectedBatch = null;
            RefreshAll();
            StatusMessage = $"Пакет №{batch.Id} «{batch.SourceName}» удалён.";
        }
        catch (Exception ex)
        {
            StatusMessage = "Не удалось удалить пакет: " + ex.Message;
            _dialogs.ShowError("Удаление пакета", ex.Message);
        }
    }

    private void ClearAll()
    {
        if (Batches.Count == 0 && Records.Count == 0)
        {
            return;
        }

        var confirmed = _dialogs.Confirm(
            "Очистка хранилища",
            "Удалить все пакеты, сохранённые записи и замечания?\n\nДействие необратимо.");

        if (!confirmed)
        {
            return;
        }

        try
        {
            _service.ClearAll();
            SelectedRecord = null;
            SelectedBatch = null;
            RefreshAll();
            StatusMessage = "Хранилище распознанных данных очищено.";
        }
        catch (Exception ex)
        {
            StatusMessage = "Не удалось очистить хранилище: " + ex.Message;
            _dialogs.ShowError("Очистка хранилища", ex.Message);
        }
    }

    private void RefreshFromUi()
    {
        try
        {
            RefreshAll();
            StatusMessage = "Данные перечитаны из БД.";
        }
        catch (Exception ex)
        {
            StatusMessage = "Не удалось обновить данные: " + ex.Message;
            _dialogs.ShowError("Обновление", ex.Message);
        }
    }

    private void ClearSearch()
    {
        SearchText = string.Empty;
        StatusMessage = "Поиск очищен.";
    }

    private void OpenDbFolder()
    {
        try
        {
            var arguments = File.Exists(DbPath)
                ? $"/select,\"{DbPath}\""
                : $"\"{Path.GetDirectoryName(DbPath)}\"";

            Process.Start(new ProcessStartInfo("explorer.exe", arguments) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            StatusMessage = "Не удалось открыть папку с БД: " + ex.Message;
        }
    }

    private static string BuildImportSummary(
        int filesCount,
        IReadOnlyList<RecognitionBatchResult> results,
        IReadOnlyList<(string File, string Error)> failures)
    {
        var builder = new StringBuilder();
        builder.AppendLine($"Обработано файлов: {filesCount}");
        builder.AppendLine(
            $"Всего записей: {results.Sum(r => r.TotalRecords)} · " +
            $"сохранено: {results.Sum(r => r.AcceptedRecords)} · " +
            $"отклонено: {results.Sum(r => r.RejectedRecords)} · " +
            $"дубликатов: {results.Sum(r => r.DuplicateRecords)}");

        if (results.Count > 0)
        {
            builder.AppendLine();
            foreach (var result in results)
            {
                builder.AppendLine(FormatResult(result));
                builder.AppendLine();
            }
        }

        if (failures.Count > 0)
        {
            builder.AppendLine("Не удалось прочитать:");
            foreach (var failure in failures)
            {
                builder.AppendLine($"✖ {Path.GetFileName(failure.File)}: {failure.Error}");
            }
        }

        return builder.ToString().TrimEnd();
    }

    private static string FormatResult(RecognitionBatchResult result)
    {
        var icon = result.Status switch
        {
            RecognitionBatchStatus.Saved => "✔",
            RecognitionBatchStatus.PartiallySaved => "⚠",
            _ => "✖"
        };

        var builder = new StringBuilder();
        builder.Append(icon).Append(' ').AppendLine(result.SourceName);
        builder.AppendLine(
            $"Записей: {result.TotalRecords} · сохранено: {result.AcceptedRecords} · " +
            $"отклонено: {result.RejectedRecords} · дубликатов: {result.DuplicateRecords} · " +
            $"статус: {RecognitionDisplay.BatchStatus(result.Status)}");

        var errors = result.Issues
            .Where(i => i.Severity == RecognitionIssueSeverity.Error)
            .Take(5)
            .ToList();

        foreach (var issue in errors)
        {
            builder.AppendLine($"   • {issue.RecordText}: {issue.Message}");
        }

        var errorCount = result.Issues.Count(i => i.Severity == RecognitionIssueSeverity.Error);
        if (errorCount > errors.Count)
        {
            builder.AppendLine($"   • и ещё ошибок: {errorCount - errors.Count} (см. вкладку «Пакеты»)");
        }

        return builder.ToString().TrimEnd();
    }

    // ---------- Схема данных (из метаданных EF Core) ----------

    private void BuildSchema()
    {
        using var db = _factory.CreateDbContext();
        var model = db.Model;

        var descriptions = new Dictionary<string, (string Title, string Description)>
        {
            ["DataVaultBatches"] = ("Пакеты распознавания", "Один импорт результатов: источник, формат, распознаватель, SHA-256, счётчики сохранённых/отклонённых/дубликатов и итоговый статус."),
            ["DataVaultRecords"] = ("Сохранённые записи", "Только корректно распознанные фискальные документы: ФД, ФПД, ФН, ККТ, ИНН, дата расчёта, операция, суммы, уверенность и дополнительные поля JSON."),
            ["DataVaultIssues"] = ("Замечания пакетов", "Причины отклонения записей и предупреждения: код, запись, поле, значение и текст. Удаляются вместе с пакетом.")
        };

        foreach (var entity in model.GetEntityTypes())
        {
            var tableName = entity.GetTableName();
            if (tableName is null)
            {
                continue;
            }

            var (title, description) = descriptions.TryGetValue(tableName, out var meta) ? meta : (tableName, string.Empty);
            var node = new DataVaultSchemaTableNode { Name = tableName, Title = title, Description = description };

            var columns = new DataVaultSchemaItemNode { Text = $"Поля ({entity.GetProperties().Count()})" };
            foreach (var property in entity.GetProperties())
            {
                var parts = new List<string>();
                var columnType = property.GetColumnType();
                var maxLength = property.GetMaxLength();
                var clrType = Nullable.GetUnderlyingType(property.ClrType) is { } underlying
                    ? underlying.Name + "?"
                    : property.ClrType.Name;

                parts.Add(maxLength.HasValue ? $"{columnType}({maxLength})" : columnType);
                parts.Add(clrType);

                if (property.IsPrimaryKey())
                {
                    parts.Add("PRIMARY KEY");
                }

                if (property.IsForeignKey())
                {
                    parts.Add("FOREIGN KEY");
                }

                parts.Add(property.IsNullable ? "NULL" : "NOT NULL");
                columns.Children.Add(new DataVaultSchemaItemNode { Text = $"{property.Name} — {string.Join(" · ", parts)}" });
            }

            node.Items.Add(columns);

            var indexes = entity.GetIndexes().ToList();
            var indexGroup = new DataVaultSchemaItemNode { Text = $"Индексы ({indexes.Count})" };
            foreach (var index in indexes)
            {
                var name = index.GetDatabaseName() ?? "(без имени)";
                var indexColumns = string.Join(", ", index.Properties.Select(p => p.Name));
                indexGroup.Children.Add(new DataVaultSchemaItemNode
                {
                    Text = $"{(index.IsUnique ? "UNIQUE" : "INDEX")}: {name} ({indexColumns})"
                });
            }

            node.Items.Add(indexGroup);

            var foreignKeys = entity.GetForeignKeys().ToList();
            var relationGroup = new DataVaultSchemaItemNode { Text = $"Связи ({foreignKeys.Count})" };
            foreach (var foreignKey in foreignKeys)
            {
                var principalTable = foreignKey.PrincipalEntityType.GetTableName();
                var fromColumns = string.Join(", ", foreignKey.Properties.Select(p => p.Name));
                var toColumns = string.Join(", ", foreignKey.PrincipalKey.Properties.Select(p => p.Name));
                var onDelete = foreignKey.DeleteBehavior switch
                {
                    DeleteBehavior.Cascade => "ON DELETE CASCADE",
                    DeleteBehavior.SetNull => "ON DELETE SET NULL",
                    _ => $"ON DELETE {foreignKey.DeleteBehavior}"
                };

                relationGroup.Children.Add(new DataVaultSchemaItemNode
                {
                    Text = $"{tableName}.{fromColumns} → {principalTable}.{toColumns} · {onDelete}"
                });
            }

            node.Items.Add(relationGroup);
            SchemaTables.Add(node);
        }
    }
}

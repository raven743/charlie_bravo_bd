using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Data;
using FiscalImport.App.Infrastructure;
using FiscalImport.App.Services;
using FiscalImport.Core.Data;
using FiscalImport.Core.Import;
using FiscalImport.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace FiscalImport.App.ViewModels;

/// <summary>
/// ViewModel компонента импорта фискальных чеков: пакеты, чеки, исходные реквизиты,
/// статистика и схема БД. Не зависит от <see cref="System.Windows.Application"/>
/// и может создаваться хост-приложением (CheckControl) через FiscalImportBootstrapper
/// или напрямую с собственными <c>IDbContextFactory&lt;FiscalDbContext&gt;</c> и <c>IDialogService</c>.
/// </summary>
public sealed class FiscalImportViewModel : ObservableObject
{
    private const int ReceiptLoadLimit = 2000;

    private readonly IDbContextFactory<FiscalDbContext> _factory;
    private readonly IDialogService _dialogs;
    private readonly ImportService _importService;
    private readonly DemoDataGenerator _demoGenerator;
    private readonly string _samplesDirectory;

    private bool _suppressFilters;

    private ImportPackage? _selectedPackage;
    private PackageFilterOption? _selectedPackageFilter;
    private Receipt? _selectedReceipt;

    private string _searchText = string.Empty;
    private string _requisiteSearchText = string.Empty;
    private DateTime? _dateFrom;
    private DateTime? _dateTo;

    private string _statusMessage = "Готово";
    private bool _isBusy;
    private int _visibleReceiptsCount;
    private int _loadedReceiptsCount;
    private int _totalReceiptsCount;
    private int _totalRequisitesCount;
    private int _warningsCount;
    private decimal _totalSum;

    public FiscalImportViewModel(
        IDbContextFactory<FiscalDbContext> factory,
        IDialogService dialogs,
        string dbPath,
        string samplesDirectory)
    {
        _factory = factory;
        _dialogs = dialogs;
        DbPath = dbPath;
        _samplesDirectory = samplesDirectory;

        _importService = new ImportService(factory);
        _demoGenerator = new DemoDataGenerator(factory);

        ReceiptsView = CollectionViewSource.GetDefaultView(Receipts);
        ReceiptsView.Filter = FilterReceipt;

        ImportFileCommand = new AsyncRelayCommand(ImportFileFromDialogAsync);
        AddDemoCommand = new AsyncRelayCommand(AddDemoAsync);
        RefreshCommand = new RelayCommand(RefreshFromUi);
        DeletePackageCommand = new RelayCommand(DeleteSelectedPackage, () => SelectedPackage is not null);
        ClearAllCommand = new RelayCommand(ClearAll);
        ClearFiltersCommand = new RelayCommand(ClearFilters);
        OpenRequisitesCommand = new RelayCommand(OpenRequisites, () => SelectedReceipt is not null);
        ShowPackageReceiptsCommand = new RelayCommand(ShowPackageReceipts, () => SelectedPackage is not null);
        OpenDbFolderCommand = new RelayCommand(OpenDbFolder);

        BuildSchema();
        RefreshAll();
    }

    /// <summary>Запрос на переключение на вкладку «Исходные реквизиты».</summary>
    public event Action? RequisitesRequested;

    /// <summary>Запрос на переключение на вкладку «Чеки».</summary>
    public event Action? ReceiptsRequested;

    // ---------- Коллекции ----------

    /// <summary>Пакеты импорта (все, из БД).</summary>
    public ObservableCollection<ImportPackage> Packages { get; } = new();

    /// <summary>Варианты фильтра по пакету (первый — «Все пакеты»).</summary>
    public ObservableCollection<PackageFilterOption> PackageFilters { get; } = new();

    /// <summary>Последние загруженные чеки (до <see cref="ReceiptLoadLimit"/>).</summary>
    public ObservableCollection<Receipt> Receipts { get; } = new();

    /// <summary>Исходные реквизиты выбранного чека.</summary>
    public ObservableCollection<SourceRequisite> Requisites { get; } = new();

    /// <summary>Представление чеков с фильтрацией (поиск, пакет, период).</summary>
    public ICollectionView ReceiptsView { get; }

    /// <summary>Дерево таблиц БД, построенное по метаданным EF Core.</summary>
    public ObservableCollection<SchemaTableNode> SchemaTables { get; } = new();

    // ---------- Команды ----------

    public AsyncRelayCommand ImportFileCommand { get; }

    public AsyncRelayCommand AddDemoCommand { get; }

    public RelayCommand RefreshCommand { get; }

    public RelayCommand DeletePackageCommand { get; }

    public RelayCommand ClearAllCommand { get; }

    public RelayCommand ClearFiltersCommand { get; }

    public RelayCommand OpenRequisitesCommand { get; }

    public RelayCommand ShowPackageReceiptsCommand { get; }

    public RelayCommand OpenDbFolderCommand { get; }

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

    public int PackagesCount => Packages.Count;

    public int VisibleReceiptsCount
    {
        get => _visibleReceiptsCount;
        private set
        {
            if (Set(ref _visibleReceiptsCount, value))
            {
                OnPropertyChanged(nameof(ReceiptsSummary));
                OnPropertyChanged(nameof(IsReceiptsEmpty));
            }
        }
    }

    public int LoadedReceiptsCount
    {
        get => _loadedReceiptsCount;
        private set => Set(ref _loadedReceiptsCount, value);
    }

    public int TotalReceiptsCount
    {
        get => _totalReceiptsCount;
        private set => Set(ref _totalReceiptsCount, value);
    }

    public int TotalRequisitesCount
    {
        get => _totalRequisitesCount;
        private set => Set(ref _totalRequisitesCount, value);
    }

    public int WarningsCount
    {
        get => _warningsCount;
        private set => Set(ref _warningsCount, value);
    }

    public decimal TotalSum
    {
        get => _totalSum;
        private set
        {
            if (Set(ref _totalSum, value))
            {
                OnPropertyChanged(nameof(TotalSumText));
            }
        }
    }

    public string TotalSumText => $"{TotalSum.ToString("N2", DisplayText.Culture)} ₽";

    public string ReceiptsSummary
    {
        get
        {
            if (Receipts.Count == 0)
            {
                return "Чеков нет";
            }

            var text = $"Показано: {VisibleReceiptsCount} из {LoadedReceiptsCount}";
            if (TotalReceiptsCount > LoadedReceiptsCount)
            {
                text += $" · всего в БД: {TotalReceiptsCount} (загружены последние {LoadedReceiptsCount})";
            }

            return text;
        }
    }

    public bool IsPackagesEmpty => Packages.Count == 0;

    public bool IsReceiptsEmpty => VisibleReceiptsCount == 0;

    public bool IsRequisitesEmpty => Requisites.Count == 0;

    public bool HasSelectedPackage => SelectedPackage is not null;

    public bool HasSelectedReceipt => SelectedReceipt is not null;

    public string RequisitesHeader => SelectedReceipt is null
        ? "Чек не выбран — выберите чек на вкладке «Чеки»"
        : $"{SelectedReceipt.ReceiptTitle} · {SelectedReceipt.TaxpayerName ?? "налогоплательщик не указан"} · ИНН {SelectedReceipt.TaxpayerInn} · {SelectedReceipt.OperationText} · {SelectedReceipt.TotalSumText} · пакет «{SelectedReceipt.PackageName}»";

    public string RequisitesCountText
    {
        get
        {
            if (SelectedReceipt is null)
            {
                return string.Empty;
            }

            var text = $"Реквизитов: {Requisites.Count}";
            if (!string.IsNullOrWhiteSpace(RequisiteSearchText))
            {
                text += $" (фильтр «{RequisiteSearchText.Trim()}»)";
            }

            return text;
        }
    }

    public ImportPackage? SelectedPackage
    {
        get => _selectedPackage;
        set
        {
            if (!Set(ref _selectedPackage, value))
            {
                return;
            }

            OnPropertyChanged(nameof(HasSelectedPackage));
            DeletePackageCommand.RaiseCanExecuteChanged();
            ShowPackageReceiptsCommand.RaiseCanExecuteChanged();

            if (!_suppressFilters && value is not null)
            {
                SelectedPackageFilter = PackageFilters.FirstOrDefault(f => f.PackageId == value.Id) ?? SelectedPackageFilter;
            }
        }
    }

    public PackageFilterOption? SelectedPackageFilter
    {
        get => _selectedPackageFilter;
        set
        {
            if (!Set(ref _selectedPackageFilter, value) || _suppressFilters)
            {
                return;
            }

            RefreshReceiptsView();
        }
    }

    public Receipt? SelectedReceipt
    {
        get => _selectedReceipt;
        set
        {
            if (!Set(ref _selectedReceipt, value))
            {
                return;
            }

            if (_requisiteSearchText.Length > 0)
            {
                _requisiteSearchText = string.Empty;
                OnPropertyChanged(nameof(RequisiteSearchText));
            }

            OnPropertyChanged(nameof(HasSelectedReceipt));
            OnPropertyChanged(nameof(RequisitesHeader));
            OpenRequisitesCommand.RaiseCanExecuteChanged();
            LoadRequisites();
        }
    }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (!Set(ref _searchText, value) || _suppressFilters)
            {
                return;
            }

            RefreshReceiptsView();
        }
    }

    public DateTime? DateFrom
    {
        get => _dateFrom;
        set
        {
            if (!Set(ref _dateFrom, value) || _suppressFilters)
            {
                return;
            }

            RefreshReceiptsView();
        }
    }

    public DateTime? DateTo
    {
        get => _dateTo;
        set
        {
            if (!Set(ref _dateTo, value) || _suppressFilters)
            {
                return;
            }

            RefreshReceiptsView();
        }
    }

    public string RequisiteSearchText
    {
        get => _requisiteSearchText;
        set
        {
            if (Set(ref _requisiteSearchText, value))
            {
                LoadRequisites();
            }
        }
    }

    // ---------- Загрузка данных ----------

    /// <summary>Полное обновление: пакеты, чеки, статистика.</summary>
    public void RefreshAll()
    {
        try
        {
            LoadPackages();
            LoadReceipts();
            LoadStatistics();
        }
        catch (Exception ex)
        {
            StatusMessage = "Ошибка загрузки данных: " + ex.Message;
        }
    }

    private void RefreshFromUi()
    {
        RefreshAll();
        StatusMessage = $"Данные обновлены: {DateTime.Now:HH:mm:ss}";
    }

    private void LoadPackages()
    {
        List<ImportPackage> packages;
        using (var db = _factory.CreateDbContext())
        {
            packages = db.Packages.AsNoTracking()
                .OrderByDescending(p => p.ImportedAt)
                .ThenByDescending(p => p.Id)
                .ToList();
        }

        var selectedId = SelectedPackage?.Id;
        var filterId = SelectedPackageFilter?.PackageId;

        _suppressFilters = true;
        try
        {
            Packages.Clear();
            foreach (var package in packages)
            {
                Packages.Add(package);
            }

            PackageFilters.Clear();
            PackageFilters.Add(new PackageFilterOption(null, "Все пакеты"));
            foreach (var package in packages)
            {
                PackageFilters.Add(new PackageFilterOption(package.Id, $"№{package.Id} · {package.FileName}"));
            }

            SelectedPackageFilter = PackageFilters.FirstOrDefault(f => f.PackageId == filterId) ?? PackageFilters[0];
            SelectedPackage = Packages.FirstOrDefault(p => p.Id == selectedId);
        }
        finally
        {
            _suppressFilters = false;
        }

        OnPropertyChanged(nameof(PackagesCount));
        OnPropertyChanged(nameof(IsPackagesEmpty));
        RefreshReceiptsView();
    }

    private void LoadReceipts()
    {
        List<Receipt> receipts;
        using (var db = _factory.CreateDbContext())
        {
            receipts = db.Receipts.AsNoTracking()
                .Include(r => r.ImportPackage)
                .OrderByDescending(r => r.SettlementDate)
                .ThenByDescending(r => r.Id)
                .Take(ReceiptLoadLimit)
                .ToList();
        }

        _suppressFilters = true;
        try
        {
            SelectedReceipt = null;
            Receipts.Clear();
            foreach (var receipt in receipts)
            {
                Receipts.Add(receipt);
            }

            LoadedReceiptsCount = receipts.Count;
        }
        finally
        {
            _suppressFilters = false;
        }

        RefreshReceiptsView();
    }

    private void LoadStatistics()
    {
        using var db = _factory.CreateDbContext();
        TotalReceiptsCount = db.Receipts.Count();
        TotalRequisitesCount = db.SourceRequisites.Count();
        WarningsCount = db.Receipts.Count(r => r.ValidationStatus == ValidationStatus.Warning);

        // SQLite хранит decimal как TEXT, поэтому сумму считаем на клиенте.
        TotalSum = db.Receipts.AsNoTracking().Select(r => r.TotalSum).AsEnumerable().Sum();
    }

    private void LoadRequisites()
    {
        var receipt = SelectedReceipt;
        var items = new List<SourceRequisite>();

        if (receipt is not null)
        {
            try
            {
                using var db = _factory.CreateDbContext();
                var all = db.SourceRequisites.AsNoTracking()
                    .Where(r => r.ReceiptId == receipt.Id)
                    .OrderBy(r => r.OrdinalPosition)
                    .ToList();

                var search = RequisiteSearchText.Trim();
                items = search.Length == 0
                    ? all
                    : all.Where(r =>
                            r.FieldName.Contains(search, StringComparison.OrdinalIgnoreCase)
                            || (r.FieldValue?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false)
                            || (r.Comment?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false))
                        .ToList();
            }
            catch (Exception ex)
            {
                StatusMessage = "Не удалось загрузить исходные реквизиты: " + ex.Message;
            }
        }

        Requisites.Clear();
        foreach (var item in items)
        {
            Requisites.Add(item);
        }

        OnPropertyChanged(nameof(IsRequisitesEmpty));
        OnPropertyChanged(nameof(RequisitesCountText));
    }

    private void RefreshReceiptsView()
    {
        ReceiptsView.Refresh();
        VisibleReceiptsCount = ReceiptsView.Cast<object>().Count();
    }

    // ---------- Фильтрация чеков ----------

    private bool FilterReceipt(object item)
    {
        if (item is not Receipt receipt)
        {
            return false;
        }

        if (SelectedPackageFilter?.PackageId is int packageId && receipt.ImportPackageId != packageId)
        {
            return false;
        }

        if (DateFrom is DateTime from && receipt.SettlementDate.Date < from.Date)
        {
            return false;
        }

        if (DateTo is DateTime to && receipt.SettlementDate.Date > to.Date)
        {
            return false;
        }

        var query = SearchText.Trim();
        if (query.Length > 0 && !MatchesSearch(receipt, query))
        {
            return false;
        }

        return true;
    }

    private static bool MatchesSearch(Receipt receipt, string query)
    {
        static bool Contains(string? value, string q) => value is not null && value.Contains(q, StringComparison.OrdinalIgnoreCase);

        return Contains(receipt.FiscalDocumentNumber.ToString(), query)
               || Contains(receipt.FiscalSign, query)
               || Contains(receipt.FiscalDriveNumber, query)
               || Contains(receipt.RegistrationNumber, query)
               || Contains(receipt.TaxpayerInn, query)
               || Contains(receipt.TaxpayerName, query)
               || Contains(receipt.PackageName, query)
               || Contains(receipt.OperationText, query)
               || Contains(receipt.ValidationText, query);
    }

    private void ClearFilters()
    {
        _suppressFilters = true;
        try
        {
            SearchText = string.Empty;
            DateFrom = null;
            DateTo = null;
            SelectedPackageFilter = PackageFilters.FirstOrDefault();
        }
        finally
        {
            _suppressFilters = false;
        }

        SelectedPackage = null;
        RefreshReceiptsView();
        StatusMessage = "Фильтры сброшены";
    }

    // ---------- Действия ----------

    private async Task ImportFileFromDialogAsync()
    {
        var initialDirectory = Directory.Exists(_samplesDirectory) ? _samplesDirectory : null;
        var files = _dialogs.OpenFiles(
            "Выберите файл(ы) выгрузки чеков",
            "Файлы чеков (*.csv;*.xml)|*.csv;*.xml|CSV (*.csv)|*.csv|XML (*.xml)|*.xml|Все файлы (*.*)|*.*",
            initialDirectory);

        if (files.Length > 0)
        {
            await ImportFilesAsync(files);
        }
    }

    /// <summary>Импорт одного или нескольких файлов (используется диалогом и drag-and-drop).</summary>
    public async Task ImportFilesAsync(IEnumerable<string> paths)
    {
        if (IsBusy)
        {
            return;
        }

        var files = paths.Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (files.Count == 0)
        {
            _dialogs.ShowError("Импорт", "Файлы не найдены.");
            return;
        }

        IsBusy = true;
        var blocks = new List<string>();
        var anySuccess = false;
        var lastPackageId = 0;

        try
        {
            foreach (var file in files)
            {
                StatusMessage = $"Импорт «{Path.GetFileName(file)}»…";
                var result = await _importService.ImportFileAsync(file);

                anySuccess |= result.Success;
                if (result.PackageId > 0)
                {
                    lastPackageId = result.PackageId;
                }

                var icon = result.Success ? "✔" : result.IsDuplicate ? "⚠" : "✖";
                var block = new StringBuilder();
                block.Append(icon).Append(' ').AppendLine(result.FileName);
                block.Append(result.Message);

                if (result.Errors.Count > 0)
                {
                    foreach (var error in result.Errors.Take(9))
                    {
                        block.AppendLine().Append("   • ").Append(error);
                    }

                    if (result.Errors.Count > 9)
                    {
                        block.AppendLine().Append($"   … и ещё {result.Errors.Count - 9}");
                    }
                }

                blocks.Add(block.ToString());
            }

            RefreshAll();
            if (lastPackageId > 0)
            {
                SelectedPackage = Packages.FirstOrDefault(p => p.Id == lastPackageId) ?? SelectedPackage;
            }

            var summary = string.Join("\n\n", blocks);
            if (anySuccess)
            {
                _dialogs.ShowInfo("Импорт завершён", summary);
                StatusMessage = $"Импорт завершён: {DateTime.Now:HH:mm}";
            }
            else
            {
                _dialogs.ShowError("Импорт не выполнен", summary);
                StatusMessage = "Импорт не выполнен";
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
    /// Дубликаты и ошибки не прерывают обработку остальных файлов.
    /// </summary>
    public async Task<IReadOnlyList<ImportResult>> ImportFilesSilentlyAsync(IEnumerable<string> paths)
    {
        var results = new List<ImportResult>();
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
            var lastPackageId = 0;
            foreach (var file in files)
            {
                StatusMessage = $"Импорт «{Path.GetFileName(file)}»…";
                try
                {
                    var result = await _importService.ImportFileAsync(file);
                    results.Add(result);
                    if (result.PackageId > 0)
                    {
                        lastPackageId = result.PackageId;
                    }
                }
                catch (Exception ex)
                {
                    results.Add(new ImportResult
                    {
                        FileName = Path.GetFileName(file),
                        Success = false,
                        Message = "Ошибка импорта: " + ex.Message
                    });
                }
            }

            RefreshAll();
            if (lastPackageId > 0)
            {
                SelectedPackage = Packages.FirstOrDefault(p => p.Id == lastPackageId) ?? SelectedPackage;
            }

            var imported = results.Where(r => r.Success).ToList();
            StatusMessage =
                $"Импортировано файлов: {imported.Count} · чеков: {imported.Sum(r => r.ImportedRecords)}" +
                (results.Any(r => r.IsDuplicate) ? $" · дубликатов: {results.Count(r => r.IsDuplicate)}" : string.Empty) +
                (results.Any(r => !r.Success && !r.IsDuplicate) ? $" · ошибок: {results.Count(r => !r.Success && !r.IsDuplicate)}" : string.Empty);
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
        StatusMessage = "Формирование демонстрационных пакетов…";

        try
        {
            var results = await Task.Run(() => _demoGenerator.Generate(Environment.TickCount, packageCount: 2));

            RefreshAll();

            var successful = results.Where(r => r.Success).ToList();
            if (successful.Count > 0)
            {
                var lastId = successful[^1].PackageId;
                SelectedPackage = Packages.FirstOrDefault(p => p.Id == lastId) ?? SelectedPackage;
            }

            var text = string.Join("\n", results.Select(r => $"{(r.Success ? "✔" : "✖")} {r.FileName}: {r.Message}"));
            _dialogs.ShowInfo("Демо-данные", text);
            StatusMessage = $"Добавлены демо-пакеты: {successful.Count}";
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

    private void DeleteSelectedPackage()
    {
        var package = SelectedPackage;
        if (package is null)
        {
            return;
        }

        var confirmed = _dialogs.Confirm(
            "Удаление пакета",
            $"Удалить пакет №{package.Id} «{package.FileName}»?\n\n" +
            $"Вместе с ним будут удалены чеки ({package.ImportedRecords}) и их исходные реквизиты. Действие необратимо.");

        if (!confirmed)
        {
            return;
        }

        try
        {
            using (var db = _factory.CreateDbContext())
            {
                var entity = db.Packages.FirstOrDefault(p => p.Id == package.Id);
                if (entity is not null)
                {
                    db.Packages.Remove(entity);
                    db.SaveChanges();
                }
            }

            SelectedPackage = null;
            RefreshAll();
            StatusMessage = $"Пакет №{package.Id} «{package.FileName}» удалён вместе с чеками и реквизитами.";
        }
        catch (Exception ex)
        {
            StatusMessage = "Не удалось удалить пакет: " + ex.Message;
            _dialogs.ShowError("Удаление пакета", ex.Message);
        }
    }

    private void ClearAll()
    {
        if (IsPackagesEmpty)
        {
            return;
        }

        var confirmed = _dialogs.Confirm(
            "Очистка базы",
            "Удалить все пакеты импорта?\n\nВместе с ними будут удалены все чеки и исходные реквизиты. Действие необратимо.");

        if (!confirmed)
        {
            return;
        }

        try
        {
            using (var db = _factory.CreateDbContext())
            {
                db.Packages.RemoveRange(db.Packages.ToList());
                db.SaveChanges();
            }

            SelectedPackage = null;
            RefreshAll();
            StatusMessage = "Все пакеты, чеки и исходные реквизиты удалены.";
        }
        catch (Exception ex)
        {
            StatusMessage = "Не удалось очистить базу: " + ex.Message;
            _dialogs.ShowError("Очистка базы", ex.Message);
        }
    }

    private void OpenRequisites()
    {
        if (SelectedReceipt is not null)
        {
            RequisitesRequested?.Invoke();
        }
    }

    private void ShowPackageReceipts()
    {
        if (SelectedPackage is not null)
        {
            ReceiptsRequested?.Invoke();
        }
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

    // ---------- Схема данных (из метаданных EF Core) ----------

    private void BuildSchema()
    {
        using var db = _factory.CreateDbContext();
        var model = db.Model;

        var descriptions = new Dictionary<string, (string Title, string Description)>
        {
            ["FiscalImportPackages"] = ("Пакеты импорта", "Один загруженный файл выгрузки: имя, формат, размер, SHA-256, период, счётчики записей, статус и ошибки разбора."),
            ["FiscalReceipts"] = ("Чеки", "Нормализованные фискальные документы пакета. Ключевые реквизиты вынесены в поля и проиндексированы, суммы — decimal(18,2)."),
            ["FiscalSourceRequisites"] = ("Исходные реквизиты", "Поля чека «как в исходном файле»: имя, значение, тип, номер строки, признак ключа и комментарий об отображении.")
        };

        foreach (var entity in model.GetEntityTypes())
        {
            var tableName = entity.GetTableName();
            if (tableName is null)
            {
                continue;
            }

            var (title, description) = descriptions.TryGetValue(tableName, out var meta) ? meta : (tableName, string.Empty);
            var node = new SchemaTableNode { Name = tableName, Title = title, Description = description };

            // Поля
            var columns = new SchemaItemNode { Text = $"Поля ({entity.GetProperties().Count()})" };
            foreach (var property in entity.GetProperties())
            {
                var parts = new List<string>();
                var columnType = property.GetColumnType();
                var maxLength = property.GetMaxLength();
                // Для Nullable<T> ClrType.Name даёт «Nullable`1» — показываем «T?».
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
                columns.Children.Add(new SchemaItemNode { Text = $"{property.Name} — {string.Join(" · ", parts)}" });
            }

            node.Items.Add(columns);

            // Индексы
            var indexes = entity.GetIndexes().ToList();
            var indexGroup = new SchemaItemNode { Text = $"Индексы ({indexes.Count})" };
            foreach (var index in indexes)
            {
                var name = index.GetDatabaseName() ?? "(без имени)";
                var indexColumns = string.Join(", ", index.Properties.Select(p => p.Name));
                indexGroup.Children.Add(new SchemaItemNode
                {
                    Text = $"{(index.IsUnique ? "UNIQUE" : "INDEX")}: {name} ({indexColumns})"
                });
            }

            node.Items.Add(indexGroup);

            // Связи
            var foreignKeys = entity.GetForeignKeys().ToList();
            var relationGroup = new SchemaItemNode { Text = $"Связи ({foreignKeys.Count})" };
            foreach (var foreignKey in foreignKeys)
            {
                var principalTable = foreignKey.PrincipalEntityType.GetTableName();
                var fromColumns = string.Join(", ", foreignKey.Properties.Select(p => p.Name));
                var toColumns = string.Join(", ", foreignKey.PrincipalKey.Properties.Select(p => p.Name));
                var onDelete = foreignKey.DeleteBehavior == DeleteBehavior.Cascade
                    ? "ON DELETE CASCADE"
                    : $"ON DELETE {foreignKey.DeleteBehavior}";

                relationGroup.Children.Add(new SchemaItemNode
                {
                    Text = $"{tableName}.{fromColumns} → {principalTable}.{toColumns} · {onDelete}"
                });
            }

            node.Items.Add(relationGroup);
            SchemaTables.Add(node);
        }
    }
}

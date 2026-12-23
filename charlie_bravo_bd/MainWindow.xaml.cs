using System.IO;
using System.Windows;
using System.Windows.Controls;
using charlie_bravo_bd.DataBase;
using CheckControl.Core.Data;
using CheckControl.Core.Import;
using CheckControl.Core.Models;
using DataVault.App;
using DataVault.App.ViewModels;
using FileCheck.App;
using FileCheck.App.ViewModels;
using FileCheck.Core.Models;
using FiscalImport.App;
using FiscalImport.App.ViewModels;
using Microsoft.EntityFrameworkCore;
using Microsoft.Win32;

namespace charlie_bravo_bd;

public partial class MainWindow : Window
{
    private readonly CheckControlDbContextFactory _factory;
    private readonly ImportService _importService;

    private FileCheckViewModel? _fileCheck;
    private FiscalImportViewModel? _fiscalImport;
    private DataVaultViewModel? _dataVault;

    private bool _suppressPackageSelection;
    private bool _isImporting;

    public MainWindow()
    {
        InitializeComponent();

        _factory = new CheckControlDbContextFactory(
            CommonDatabase.CreateOptions<CheckControlDbContext>());
        _importService = new ImportService(_factory);

        TxtDbPath.Text = "БД: " + CommonDatabase.DatabasePath;
        TxtDbPath.ToolTip = CommonDatabase.DatabasePath;

        RefreshAll();
        InitializeModules();
    }

    /// <summary>
    /// Подключает WPF-компоненты модулей к вкладкам главного окна.
    /// Все они работают с общей БД <see cref="CommonDatabase.DatabasePath"/>,
    /// схема которой уже создана в <see cref="App.OnStartup"/>.
    /// </summary>
    private void InitializeModules()
    {
        var samples = Path.Combine(AppContext.BaseDirectory, "Samples");

        try
        {
            var view = FileCheckBootstrapper.CreateView(new FileCheckOptions
            {
                DatabasePath = CommonDatabase.DatabasePath,
                SamplesDirectory = Path.Combine(samples, "FileCheck"),
                EnsureDatabaseCreated = false,
                SeedBuiltInProfiles = false,
                SeedDemoOnFirstRun = false
            });
            _fileCheck = view.ViewModel;
            FileCheckHost.Content = view;
        }
        catch (Exception ex)
        {
            FileCheckHost.Content = CreateModuleError("FileCheck", ex);
        }

        try
        {
            var view = FiscalImportBootstrapper.CreateView(new FiscalImportOptions
            {
                DatabasePath = CommonDatabase.DatabasePath,
                SamplesDirectory = samples,
                EnsureDatabaseCreated = false,
                SeedDemoOnFirstRun = false
            });
            _fiscalImport = view.ViewModel;
            FiscalImportHost.Content = view;
        }
        catch (Exception ex)
        {
            FiscalImportHost.Content = CreateModuleError("FiscalImport", ex);
        }

        try
        {
            var view = DataVaultBootstrapper.CreateView(new DataVaultOptions
            {
                DatabasePath = CommonDatabase.DatabasePath,
                SamplesDirectory = Path.Combine(samples, "DataVault"),
                EnsureDatabaseCreated = false,
                SeedDemoOnFirstRun = false
            });
            _dataVault = view.ViewModel;
            DataVaultHost.Content = view;
        }
        catch (Exception ex)
        {
            DataVaultHost.Content = CreateModuleError("DataVault", ex);
        }
    }

    private static TextBlock CreateModuleError(string moduleName, Exception ex)
    {
        return new TextBlock
        {
            Margin = new Thickness(16),
            TextWrapping = TextWrapping.Wrap,
            Text = $"Не удалось загрузить модуль {moduleName}.{Environment.NewLine}{Environment.NewLine}{ex}"
        };
    }

    // ---------- Отображение данных Bravo ----------

    private void RefreshAll()
    {
        List<ImportPackage> packages;
        int receiptsCount;
        decimal totalSum;

        using (var db = _factory.CreateDbContext())
        {
            packages = db.Packages.AsNoTracking()
                .OrderByDescending(p => p.ImportedAt)
                .ThenByDescending(p => p.Id)
                .ToList();

            receiptsCount = db.Receipts.Count();
            // SQLite не агрегирует decimal на стороне БД — суммируем на клиенте.
            totalSum = db.Receipts.AsNoTracking()
                .Select(r => r.TotalSum)
                .ToList()
                .Sum();
        }

        var selectedId = (GridPackages.SelectedItem as ImportPackage)?.Id;

        TxtPackagesCount.Text = packages.Count.ToString();
        TxtChecksCount.Text = receiptsCount.ToString();
        TxtTotalSum.Text = totalSum.ToString("N2", CheckControl.Core.Models.DisplayText.Culture) + " ₽";
        TxtWarningCount.Text = packages.Sum(p => p.WarningRecords).ToString();
        TxtErrorCount.Text = packages.Sum(p => p.ErrorRecords).ToString();
        TxtDuplicateCount.Text = packages.Sum(p => p.DuplicateRecords).ToString();

        _suppressPackageSelection = true;
        try
        {
            GridPackages.ItemsSource = packages;
            if (selectedId is not null)
            {
                GridPackages.SelectedItem = packages.FirstOrDefault(p => p.Id == selectedId);
            }
        }
        finally
        {
            _suppressPackageSelection = false;
        }

        PackagesEmpty.Visibility = packages.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateGrids();

        if (GridPackages.SelectedItem is null && packages.Count > 0)
        {
            TxtStatus.Text =
                $"Загружено пакетов: {packages.Count}, чеков: {receiptsCount}, сумма: " +
                totalSum.ToString("N2", CheckControl.Core.Models.DisplayText.Culture) +
                " ₽. Выберите пакет, чтобы отфильтровать чеки и журнал.";
        }
    }

    private void UpdateGrids()
    {
        var selected = GridPackages.SelectedItem as ImportPackage;
        List<Receipt> checks;
        List<RowLog> logs;

        using (var db = _factory.CreateDbContext())
        {
            var checksQuery = db.Receipts.AsNoTracking()
                .Include(r => r.ImportPackage)
                .AsQueryable();

            var logsQuery = db.RowLogs.AsNoTracking()
                .Include(l => l.ImportPackage)
                .AsQueryable();

            if (selected is not null)
            {
                checksQuery = checksQuery.Where(r => r.ImportPackageId == selected.Id);
                logsQuery = logsQuery.Where(l => l.ImportPackageId == selected.Id);
            }

            checks = checksQuery
                .OrderByDescending(r => r.SettlementDate)
                .ThenByDescending(r => r.Id)
                .ToList();

            logs = logsQuery
                .OrderByDescending(l => l.Id)
                .Take(2000)
                .ToList();
        }

        GridChecks.ItemsSource = checks;
        GridLogs.ItemsSource = logs;

        ChecksEmpty.Visibility = checks.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        LogsEmpty.Visibility = logs.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        BtnDelete.IsEnabled = selected is not null;
    }

    private void GridPackages_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressPackageSelection)
        {
            return;
        }

        UpdateGrids();

        if (GridPackages.SelectedItem is ImportPackage package)
        {
            TxtStatus.Text =
                $"Пакет №{package.Id} «{package.FileName}»: строк {package.TotalRecords}, принято {package.ImportedRecords}, " +
                $"с предупреждениями {package.WarningRecords}, ошибок {package.ErrorRecords}, повторов {package.DuplicateRecords}.";
        }
    }

    private void MainTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // Событие всплывает и от вложенных TabControl — реагируем только на внешние вкладки.
        if (!ReferenceEquals(e.OriginalSource, MainTabs))
        {
            return;
        }

        switch (MainTabs.SelectedIndex)
        {
            case 0:
                RefreshAll();
                break;
            case 1:
                _fileCheck?.RefreshAll();
                break;
            case 2:
                _fiscalImport?.RefreshAll();
                break;
            case 3:
                _dataVault?.RefreshAll();
                break;
        }
    }

    // ---------- Кнопки ----------

    private async void BtnImport_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Выберите файлы выгрузки чеков",
            Multiselect = true,
            Filter = "Файлы выгрузки (*.csv;*.xlsx;*.xml)|*.csv;*.xlsx;*.xml|" +
                     "CSV (*.csv)|*.csv|Excel (*.xlsx)|*.xlsx|XML (*.xml)|*.xml|Все файлы (*.*)|*.*"
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        await ImportPathsAsync(dialog.FileNames);
    }

    private async void BtnDemo_Click(object sender, RoutedEventArgs e)
    {
        var samples = Path.Combine(AppContext.BaseDirectory, "Samples");
        if (!Directory.Exists(samples))
        {
            MessageBox.Show("Папка Samples не найдена рядом с программой.", "Демо-данные",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var files = Directory.GetFiles(samples)
            .Where(f => f.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase)
                        || f.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)
                        || f.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f)
            .ToList();

        if (files.Count == 0)
        {
            MessageBox.Show("В папке Samples нет файлов CSV/XLSX/XML.", "Демо-данные",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        await ImportPathsAsync(files);
    }

    private void BtnRefresh_Click(object sender, RoutedEventArgs e)
    {
        RefreshAll();
        _fileCheck?.RefreshAll();
        _fiscalImport?.RefreshAll();
        _dataVault?.RefreshAll();
        TxtStatus.Text = $"Данные обновлены: {DateTime.Now:HH:mm:ss}";
    }

    private void BtnDelete_Click(object sender, RoutedEventArgs e)
    {
        if (GridPackages.SelectedItem is not ImportPackage package)
        {
            return;
        }

        var confirmed = MessageBox.Show(
            $"Удалить источник (пакет импорта) №{package.Id} «{package.FileName}»?\n\n" +
            $"Вместе с ним будут удалены чеки этого пакета ({package.ImportedRecords}), их исходные реквизиты " +
            $"и журнал обработки строк. Действие необратимо.",
            "Удаление источника",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (confirmed != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            using (var db = _factory.CreateDbContext())
            {
                var receiptIds = db.Receipts
                    .Where(r => r.ImportPackageId == package.Id)
                    .Select(r => r.Id);

                db.SourceRequisites.Where(s => receiptIds.Contains(s.ReceiptId)).ExecuteDelete();
                db.Receipts.Where(r => r.ImportPackageId == package.Id).ExecuteDelete();
                db.RowLogs.Where(l => l.ImportPackageId == package.Id).ExecuteDelete();
                db.Packages.Where(p => p.Id == package.Id).ExecuteDelete();
            }

            RefreshAll();
            TxtStatus.Text =
                $"Источник «{package.FileName}» удалён вместе с чеками ({package.ImportedRecords}), реквизитами и журналом обработки строк.";
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                "Не удалось удалить источник: " + ex.Message,
                "Удаление источника",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    // ---------- Импорт и автоматическая обработка ----------

    private void Bravo_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void Bravo_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
        {
            e.Handled = true;
            await ImportPathsAsync(files);
        }
    }

    private async Task ImportPathsAsync(IEnumerable<string> paths)
    {
        if (_isImporting)
        {
            return;
        }

        var files = paths.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (files.Count == 0)
        {
            return;
        }

        _isImporting = true;
        BtnImport.IsEnabled = false;
        try
        {
            var results = new List<ImportResult>();
            var importedPaths = new List<string>();
            var messages = new List<string>();

            foreach (var path in files)
            {
                TxtStatus.Text = $"Импорт «{Path.GetFileName(path)}»…";
                try
                {
                    var result = await Task.Run(() => _importService.ImportFile(path));
                    results.Add(result);
                    if (result.Success && !result.IsDuplicate)
                    {
                        importedPaths.Add(path);
                    }

                    messages.Add($"{result.FileName}: {result.Message}");
                }
                catch (Exception ex)
                {
                    var name = Path.GetFileName(path);
                    messages.Add($"{name}: ошибка — {ex.Message}");
                    results.Add(ImportResult.Failed(name, "Ошибка импорта: " + ex.Message));
                }
            }

            RefreshAll();

            var lastPackageId = results.LastOrDefault(r => r.PackageId > 0)?.PackageId;
            if (lastPackageId is > 0)
            {
                var package = GridPackages.Items.OfType<ImportPackage>().FirstOrDefault(p => p.Id == lastPackageId);
                if (package is not null)
                {
                    GridPackages.SelectedItem = package;
                }
            }

            var imported = results.Count(r => r.Success && !r.IsDuplicate);
            var duplicates = results.Count(r => r.IsDuplicate);
            var failed = results.Count - imported - duplicates;

            var importSummary =
                $"Импорт: файлов {files.Count}, загружено {imported}" +
                (duplicates > 0 ? $", повторов {duplicates}" : string.Empty) +
                (failed > 0 ? $", ошибок {failed}" : string.Empty);

            if (importedPaths.Count == 0)
            {
                TxtStatus.Text = importSummary + " · " + string.Join(" | ", messages);
                return;
            }

            TxtStatus.Text = importSummary + " · автоматическая обработка…";

            // Остальные вкладки наполняются автоматически по тем же файлам.
            var moduleSummary = new List<string>();

            if (_fileCheck is not null)
            {
                try
                {
                    var checkResults = await _fileCheck.CheckFilesSilentlyAsync(importedPaths);
                    if (checkResults.Count > 0)
                    {
                        var passed = checkResults.Count(r => r.Completed && r.Status == RunStatus.Passed);
                        var warned = checkResults.Count(r => r.Completed && r.Status == RunStatus.PassedWithWarnings);
                        var failedRuns = checkResults.Count(r => !r.Completed || r.Status == RunStatus.Failed);
                        moduleSummary.Add(
                            $"FileCheck: {checkResults.Count} проверено, {passed} пройдено, {warned} с замечаниями, {failedRuns} не пройдено");
                    }
                }
                catch (Exception ex)
                {
                    moduleSummary.Add("FileCheck: ошибка — " + ex.Message);
                }
            }

            if (_fiscalImport is not null)
            {
                try
                {
                    var fiscalResults = await _fiscalImport.ImportFilesSilentlyAsync(importedPaths);
                    if (fiscalResults.Count > 0)
                    {
                        moduleSummary.Add(
                            $"FiscalImport: пакетов {fiscalResults.Count(r => r.Success)}, чеков {fiscalResults.Sum(r => r.ImportedRecords)}");

                    }
                }
                catch (Exception ex)
                {
                    moduleSummary.Add("FiscalImport: ошибка — " + ex.Message);
                }
            }

            if (_dataVault is not null)
            {
                try
                {
                    var vaultResults = await _dataVault.ImportFilesSilentlyAsync(importedPaths);
                    if (vaultResults.Count > 0)
                    {
                        moduleSummary.Add(
                            $"DataVault: сохранено {vaultResults.Sum(r => r.AcceptedRecords)}, отклонено {vaultResults.Sum(r => r.RejectedRecords)}");
                    }
                }
                catch (Exception ex)
                {
                    moduleSummary.Add("DataVault: ошибка — " + ex.Message);
                }
            }

            TxtStatus.Text = moduleSummary.Count > 0
                ? importSummary + " · " + string.Join(" · ", moduleSummary)
                : importSummary;
        }
        finally
        {
            _isImporting = false;
            BtnImport.IsEnabled = true;
        }
    }
}

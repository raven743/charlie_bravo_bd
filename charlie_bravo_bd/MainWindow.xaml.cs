using System.IO;
using System.Windows;
using System.Windows.Controls;
using CheckControl.Core.Data;
using CheckControl.Core.Import;
using CheckControl.Core.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Win32;

namespace charlie_bravo_bd;

public partial class MainWindow : Window
{
    private readonly CheckControlDbContextFactory _factory;
    private readonly ImportService _importService;

    public MainWindow()
    {
        InitializeComponent();

        var dbPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CheckControl",
            "checkcontrol.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);

        var options = new DbContextOptionsBuilder<CheckControlDbContext>()
            .UseSqlite($"Data Source={dbPath}")
            .Options;

        _factory = new CheckControlDbContextFactory(options);
        _importService = new ImportService(_factory);

        using (var db = _factory.CreateDbContext())
        {
            DbInitializer.EnsureSchema(db);
        }

        TxtDbPath.Text = "БД: " + dbPath;
        RefreshAll();
    }

    private void RefreshAll()
    {
        using var db = _factory.CreateDbContext();

        var packages = db.Packages.AsNoTracking()
            .OrderByDescending(p => p.ImportedAt)
            .ToList();

        var checks = db.Receipts.AsNoTracking()
            .Include(r => r.ImportPackage)
            .OrderByDescending(r => r.SettlementDate)
            .ToList();

        var logs = db.RowLogs.AsNoTracking()
            .Include(l => l.ImportPackage)
            .OrderByDescending(l => l.Id)
            .Take(1000)
            .ToList();

        var selectedId = (GridPackages.SelectedItem as ImportPackage)?.Id;

        GridPackages.ItemsSource = packages;
        GridChecks.ItemsSource = checks;
        GridLogs.ItemsSource = logs;

        if (selectedId is not null)
        {
            GridPackages.SelectedItem = packages.FirstOrDefault(p => p.Id == selectedId);
        }
    }

    private void BtnImport_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Выберите файлы XLSX и XML с чеками",
            Multiselect = true,
            Filter = "Файлы XLSX и XML (*.xlsx;*.xml)|*.xlsx;*.xml|" +
                     "Excel (*.xlsx)|*.xlsx|XML (*.xml)|*.xml|Все файлы (*.*)|*.*"
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        ImportPaths(dialog.FileNames);
    }

    private void ImportPaths(IEnumerable<string> paths)
    {
        var files = paths.ToList();
        var messages = new List<string>();
        var duplicates = new List<string>();
        var processed = 0;

        foreach (var path in files)
        {
            try
            {
                var result = _importService.ImportFile(path);

                if (result.IsDuplicate)
                {
                    duplicates.Add(result.Message);
                }

                messages.Add($"{result.FileName}: {result.Message}");
                processed++;
            }
            catch (Exception ex)
            {
                messages.Add($"{Path.GetFileName(path)}: ошибка — {ex.Message}");
            }
        }

        RefreshAll();

        TxtStatus.Text = $"Обработано файлов: {processed} из {files.Count}. " + string.Join(" | ", messages);

        if (duplicates.Count > 0)
        {
            MessageBox.Show(
                string.Join(Environment.NewLine, duplicates),
                "Повторный импорт",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
    }

    private void BtnDemo_Click(object sender, RoutedEventArgs e)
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
            MessageBox.Show("В папке Samples нет файлов XLSX/XML.", "Демо-данные",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        ImportPaths(files);
    }

    private void BtnRefresh_Click(object sender, RoutedEventArgs e) => RefreshAll();

    private void GridPackages_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (GridPackages.SelectedItem is not ImportPackage package)
        {
            return;
        }

        using var db = _factory.CreateDbContext();
        GridChecks.ItemsSource = db.Receipts.AsNoTracking()
            .Include(r => r.ImportPackage)
            .Where(r => r.ImportPackageId == package.Id)
            .OrderByDescending(r => r.SettlementDate)
            .ToList();

        TxtStatus.Text =
            $"Пакет «{package.FileName}»: строк {package.TotalRecords}, успешно {package.SuccessRecords}, " +
            $"с замечаниями {package.WarningRecords}, ошибок {package.ErrorRecords}, повторов {package.DuplicateRecords}.";
    }
}

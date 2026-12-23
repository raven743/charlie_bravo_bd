using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Data;
using FileCheck.App.Infrastructure;
using FileCheck.App.Services;
using FileCheck.Core.Data;
using FileCheck.Core.Demo;
using FileCheck.Core.Models;
using FileCheck.Core.Profiles;
using FileCheck.Core.Validation;
using Microsoft.EntityFrameworkCore;

namespace FileCheck.App.ViewModels;

/// <summary>
/// ViewModel компонента проверки файлов: история проверок, замечания выбранной проверки,
/// профили и правила, схема БД. Не зависит от <see cref="System.Windows.Application"/>
/// и может создаваться хост-приложением (CheckControl) через FileCheckBootstrapper
/// или напрямую с собственными <c>IDbContextFactory&lt;FileCheckDbContext&gt;</c> и <c>IDialogService</c>.
/// </summary>
public sealed class FileCheckViewModel : ObservableObject
{
    private readonly IDbContextFactory<FileCheckDbContext> _factory;
    private readonly IDialogService _dialogs;
    private readonly ValidationService _validationService;
    private readonly ProfileService _profileService;
    private readonly DemoDataGenerator _demoGenerator;
    private readonly string _samplesDirectory;

    private bool _suppressRunSelection;
    private bool _suppressProfileSelection;
    private bool _suppressIssueFilters;

    private ValidationRun? _selectedRun;
    private ValidationProfile? _selectedProfile;
    private RuleItemViewModel? _selectedRule;

    private string _issueSearchText = string.Empty;
    private IssueSeverityFilterOption? _selectedSeverityFilter;
    private IssueScopeFilterOption? _selectedScopeFilter;

    private string _statusMessage = "Готово";
    private bool _isBusy;
    private int _visibleIssuesCount;

    public FileCheckViewModel(
        IDbContextFactory<FileCheckDbContext> factory,
        IDialogService dialogs,
        string dbPath,
        string samplesDirectory,
        string demoDirectory)
    {
        _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        DbPath = dbPath;
        _samplesDirectory = samplesDirectory;

        _validationService = new ValidationService(factory);
        _profileService = new ProfileService(factory);
        _demoGenerator = new DemoDataGenerator(factory, demoDirectory);

        SeverityFilters.Add(new IssueSeverityFilterOption(null, "Все важности"));
        SeverityFilters.Add(new IssueSeverityFilterOption(IssueSeverity.Error, "Только ошибки"));
        SeverityFilters.Add(new IssueSeverityFilterOption(IssueSeverity.Warning, "Только предупреждения"));
        _selectedSeverityFilter = SeverityFilters[0];

        ScopeFilters.Add(new IssueScopeFilterOption(null, "Все области"));
        ScopeFilters.Add(new IssueScopeFilterOption(IssueScope.Structure, "Структура файла"));
        ScopeFilters.Add(new IssueScopeFilterOption(IssueScope.Header, "Заголовок / поля"));
        ScopeFilters.Add(new IssueScopeFilterOption(IssueScope.Record, "Записи"));
        _selectedScopeFilter = ScopeFilters[0];

        IssuesView = CollectionViewSource.GetDefaultView(Issues);
        IssuesView.Filter = FilterIssue;

        CheckFileCommand = new AsyncRelayCommand(CheckFileFromDialogAsync);
        AddDemoCommand = new AsyncRelayCommand(AddDemoAsync);
        RefreshCommand = new RelayCommand(RefreshFromUi);
        DeleteRunCommand = new RelayCommand(DeleteSelectedRun, () => SelectedRun is not null);
        ClearAllCommand = new RelayCommand(ClearAll);
        ShowRunIssuesCommand = new RelayCommand(ShowRunIssues, () => SelectedRun is not null);
        OpenDbFolderCommand = new RelayCommand(OpenDbFolder);
        ClearIssueFiltersCommand = new RelayCommand(ClearIssueFilters);

        DuplicateProfileCommand = new RelayCommand(DuplicateSelectedProfile, () => SelectedProfile is not null);
        DeleteProfileCommand = new RelayCommand(DeleteSelectedProfile, () => SelectedProfile is { IsBuiltIn: false });
        AddRuleCommand = new RelayCommand(AddRule, () => CanEditSelectedProfile);
        EditRuleCommand = new RelayCommand(EditRule, () => CanEditSelectedProfile && SelectedRule is not null);
        DeleteRuleCommand = new RelayCommand(DeleteRule, () => CanEditSelectedProfile && SelectedRule is not null);

        BuildSchema();
        RefreshAll();
    }

    /// <summary>Запрос на переключение на вкладку «Замечания».</summary>
    public event Action? IssuesRequested;

    // ---------- Коллекции ----------

    /// <summary>История проверок (все, из БД, сначала новые).</summary>
    public ObservableCollection<ValidationRun> Runs { get; } = new();

    /// <summary>Все замечания выбранной проверки.</summary>
    public ObservableCollection<ValidationIssue> Issues { get; } = new();

    /// <summary>Представление замечаний с фильтрацией по важности, области и тексту.</summary>
    public ICollectionView IssuesView { get; }

    /// <summary>Профили проверки с правилами.</summary>
    public ObservableCollection<ValidationProfile> Profiles { get; } = new();

    /// <summary>Строки таблицы правил выбранного профиля.</summary>
    public ObservableCollection<RuleItemViewModel> Rules { get; } = new();

    /// <summary>Дерево таблиц БД, построенное по метаданным EF Core.</summary>
    public ObservableCollection<SchemaTableNode> SchemaTables { get; } = new();

    public ObservableCollection<IssueSeverityFilterOption> SeverityFilters { get; } = new();

    public ObservableCollection<IssueScopeFilterOption> ScopeFilters { get; } = new();

    // ---------- Команды ----------

    public AsyncRelayCommand CheckFileCommand { get; }

    public AsyncRelayCommand AddDemoCommand { get; }

    public RelayCommand RefreshCommand { get; }

    public RelayCommand DeleteRunCommand { get; }

    public RelayCommand ClearAllCommand { get; }

    public RelayCommand ShowRunIssuesCommand { get; }

    public RelayCommand OpenDbFolderCommand { get; }

    public RelayCommand ClearIssueFiltersCommand { get; }

    public RelayCommand DuplicateProfileCommand { get; }

    public RelayCommand DeleteProfileCommand { get; }

    public RelayCommand AddRuleCommand { get; }

    public RelayCommand EditRuleCommand { get; }

    public RelayCommand DeleteRuleCommand { get; }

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

    // ---------- История проверок ----------

    public int RunsCount => Runs.Count;

    public int PassedRunsCount => Runs.Count(r => r.Status == RunStatus.Passed);

    public int WarningRunsCount => Runs.Count(r => r.Status == RunStatus.PassedWithWarnings);

    public int FailedRunsCount => Runs.Count(r => r.Status == RunStatus.Failed);

    public int TotalErrorsCount => Runs.Sum(r => r.ErrorsCount);

    public int TotalWarningsCount => Runs.Sum(r => r.WarningsCount);

    public string IssuesTotalsText => $"{TotalErrorsCount} / {TotalWarningsCount}";

    public bool IsRunsEmpty => Runs.Count == 0;

    public bool HasSelectedRun => SelectedRun is not null;

    public ValidationRun? SelectedRun
    {
        get => _selectedRun;
        set
        {
            if (!Set(ref _selectedRun, value))
            {
                return;
            }

            OnPropertyChanged(nameof(HasSelectedRun));
            OnPropertyChanged(nameof(IssuesHeader));
            OnPropertyChanged(nameof(IssuesEmptyTitle));
            OnPropertyChanged(nameof(IssuesEmptyHint));
            DeleteRunCommand.RaiseCanExecuteChanged();
            ShowRunIssuesCommand.RaiseCanExecuteChanged();

            if (_suppressRunSelection)
            {
                return;
            }

            ResetIssueFilters();
            LoadIssues();
        }
    }

    // ---------- Замечания ----------

    public string IssueSearchText
    {
        get => _issueSearchText;
        set
        {
            if (!Set(ref _issueSearchText, value) || _suppressIssueFilters)
            {
                return;
            }

            RefreshIssuesView();
        }
    }

    public IssueSeverityFilterOption? SelectedSeverityFilter
    {
        get => _selectedSeverityFilter;
        set
        {
            if (!Set(ref _selectedSeverityFilter, value) || _suppressIssueFilters)
            {
                return;
            }

            RefreshIssuesView();
        }
    }

    public IssueScopeFilterOption? SelectedScopeFilter
    {
        get => _selectedScopeFilter;
        set
        {
            if (!Set(ref _selectedScopeFilter, value) || _suppressIssueFilters)
            {
                return;
            }

            RefreshIssuesView();
        }
    }

    public int IssuesCount => Issues.Count;

    public int VisibleIssuesCount
    {
        get => _visibleIssuesCount;
        private set
        {
            if (!Set(ref _visibleIssuesCount, value))
            {
                return;
            }

            OnPropertyChanged(nameof(IssuesSummary));
            OnPropertyChanged(nameof(IsIssuesEmpty));
            OnPropertyChanged(nameof(IssuesEmptyTitle));
            OnPropertyChanged(nameof(IssuesEmptyHint));
        }
    }

    public bool IsIssuesEmpty => VisibleIssuesCount == 0;

    public string IssuesSummary => SelectedRun is null
        ? string.Empty
        : $"Показано: {VisibleIssuesCount} из {Issues.Count}";

    public string IssuesHeader
    {
        get
        {
            var run = SelectedRun;
            if (run is null)
            {
                return "Проверка не выбрана — выберите проверку на вкладке «Проверки»";
            }

            return $"{run.FileName} · {run.StatusText} · профиль «{run.ProfileName}» · записей: {run.TotalRecords} · " +
                   $"ошибок: {run.ErrorsCount} · предупреждений: {run.WarningsCount}";
        }
    }

    public string IssuesEmptyTitle => SelectedRun is null
        ? "Проверка не выбрана"
        : Issues.Count == 0
            ? "Замечаний нет"
            : "Замечания не найдены";

    public string IssuesEmptyHint => SelectedRun is null
        ? "Выберите проверку в таблице на вкладке «Проверки» — здесь появятся её замечания."
        : Issues.Count == 0
            ? "У выбранной проверки замечаний нет: структура файла корректна, обязательные поля заполнены."
            : "Ни одно замечание не подходит под выбранные важность, область и строку поиска. Сбросьте фильтры.";

    // ---------- Профили и правила ----------

    public int ProfilesCount => Profiles.Count;

    public bool IsProfilesEmpty => Profiles.Count == 0;

    public bool HasSelectedProfile => SelectedProfile is not null;

    public bool CanEditSelectedProfile => SelectedProfile is { IsBuiltIn: false };

    public bool IsSelectedProfileBuiltIn => SelectedProfile is { IsBuiltIn: true };

    public string SelectedProfileRulesSummary => SelectedProfile?.RulesSummary ?? string.Empty;

    public bool IsRulesEmpty => Rules.Count == 0;

    public bool HasSelectedRule => SelectedRule is not null;

    public ValidationProfile? SelectedProfile
    {
        get => _selectedProfile;
        set
        {
            if (!Set(ref _selectedProfile, value))
            {
                return;
            }

            OnPropertyChanged(nameof(HasSelectedProfile));
            OnPropertyChanged(nameof(CanEditSelectedProfile));
            OnPropertyChanged(nameof(IsSelectedProfileBuiltIn));
            OnPropertyChanged(nameof(SelectedProfileRulesSummary));
            RaiseProfileCommandStates();

            if (_suppressProfileSelection)
            {
                return;
            }

            LoadRules();
        }
    }

    public RuleItemViewModel? SelectedRule
    {
        get => _selectedRule;
        set
        {
            if (!Set(ref _selectedRule, value))
            {
                return;
            }

            OnPropertyChanged(nameof(HasSelectedRule));
            EditRuleCommand.RaiseCanExecuteChanged();
            DeleteRuleCommand.RaiseCanExecuteChanged();
        }
    }

    // ---------- Загрузка данных ----------

    /// <summary>Полное обновление: профили, история проверок, замечания выбранной проверки.</summary>
    public void RefreshAll()
    {
        try
        {
            LoadProfiles();
            LoadRuns();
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

    private void LoadRuns()
    {
        List<ValidationRun> runs;
        using (var db = _factory.CreateDbContext())
        {
            runs = db.Runs.AsNoTracking()
                .OrderByDescending(r => r.CheckedAt)
                .ThenByDescending(r => r.Id)
                .ToList();
        }

        var selectedId = SelectedRun?.Id;

        _suppressRunSelection = true;
        try
        {
            Runs.Clear();
            foreach (var run in runs)
            {
                Runs.Add(run);
            }

            SelectedRun = Runs.FirstOrDefault(r => r.Id == selectedId) ?? Runs.FirstOrDefault();
        }
        finally
        {
            _suppressRunSelection = false;
        }

        OnPropertyChanged(nameof(RunsCount));
        OnPropertyChanged(nameof(PassedRunsCount));
        OnPropertyChanged(nameof(WarningRunsCount));
        OnPropertyChanged(nameof(FailedRunsCount));
        OnPropertyChanged(nameof(TotalErrorsCount));
        OnPropertyChanged(nameof(TotalWarningsCount));
        OnPropertyChanged(nameof(IssuesTotalsText));
        OnPropertyChanged(nameof(IsRunsEmpty));

        LoadIssues();
    }

    private void LoadProfiles(int? selectProfileId = null)
    {
        var profiles = _profileService.GetProfiles();
        var targetId = selectProfileId ?? SelectedProfile?.Id;

        _suppressProfileSelection = true;
        try
        {
            Profiles.Clear();
            foreach (var profile in profiles)
            {
                Profiles.Add(profile);
            }

            SelectedProfile = Profiles.FirstOrDefault(p => p.Id == targetId) ?? Profiles.FirstOrDefault();
        }
        finally
        {
            _suppressProfileSelection = false;
        }

        OnPropertyChanged(nameof(ProfilesCount));
        OnPropertyChanged(nameof(IsProfilesEmpty));
        LoadRules();
    }

    private void LoadRules()
    {
        SelectedRule = null;
        Rules.Clear();

        if (SelectedProfile is not null)
        {
            foreach (var rule in SelectedProfile.Rules.OrderBy(r => r.SortOrder).ThenBy(r => r.Id))
            {
                Rules.Add(new RuleItemViewModel(rule, OnRuleFlagsChanged));
            }
        }

        OnPropertyChanged(nameof(IsRulesEmpty));
        OnPropertyChanged(nameof(SelectedProfileRulesSummary));
        EditRuleCommand.RaiseCanExecuteChanged();
        DeleteRuleCommand.RaiseCanExecuteChanged();
    }

    private void LoadIssues()
    {
        var run = SelectedRun;
        var items = new List<ValidationIssue>();

        if (run is not null)
        {
            try
            {
                using var db = _factory.CreateDbContext();
                items = db.Issues.AsNoTracking()
                    .Where(i => i.RunId == run.Id)
                    .OrderBy(i => i.SortOrder)
                    .ThenBy(i => i.Id)
                    .ToList();
            }
            catch (Exception ex)
            {
                StatusMessage = "Не удалось загрузить замечания: " + ex.Message;
            }
        }

        Issues.Clear();
        foreach (var item in items)
        {
            Issues.Add(item);
        }

        OnPropertyChanged(nameof(IssuesCount));
        OnPropertyChanged(nameof(IssuesHeader));
        RefreshIssuesView();
    }

    private void RefreshIssuesView()
    {
        IssuesView.Refresh();
        VisibleIssuesCount = IssuesView.Cast<object>().Count();
        OnPropertyChanged(nameof(IssuesEmptyHint));
    }

    // ---------- Фильтрация замечаний ----------

    private bool FilterIssue(object item)
    {
        if (item is not ValidationIssue issue)
        {
            return false;
        }

        if (SelectedSeverityFilter?.Severity is IssueSeverity severity && issue.Severity != severity)
        {
            return false;
        }

        if (SelectedScopeFilter?.Scope is IssueScope scope && issue.Scope != scope)
        {
            return false;
        }

        var query = IssueSearchText.Trim();
        if (query.Length == 0)
        {
            return true;
        }

        static bool Contains(string? value, string text) =>
            value is not null && value.Contains(text, StringComparison.OrdinalIgnoreCase);

        return Contains(issue.Code, query)
               || Contains(issue.Message, query)
               || Contains(issue.FieldName, query)
               || Contains(issue.Value, query)
               || Contains(issue.LocationText, query)
               || Contains(issue.SeverityText, query)
               || Contains(issue.ScopeText, query);
    }

    private void ResetIssueFilters()
    {
        _suppressIssueFilters = true;
        try
        {
            IssueSearchText = string.Empty;
            SelectedSeverityFilter = SeverityFilters.FirstOrDefault();
            SelectedScopeFilter = ScopeFilters.FirstOrDefault();
        }
        finally
        {
            _suppressIssueFilters = false;
        }
    }

    private void ClearIssueFilters()
    {
        ResetIssueFilters();
        RefreshIssuesView();
        StatusMessage = "Фильтры замечаний сброшены";
    }

    // ---------- Действия с проверками ----------

    private async Task CheckFileFromDialogAsync()
    {
        if (IsBusy)
        {
            return;
        }

        var profile = SelectedProfile;
        if (profile is null)
        {
            _dialogs.ShowError("Проверка файла", "Не выбран профиль проверки. Выберите профиль в списке профилей.");
            return;
        }

        var initialDirectory = Directory.Exists(_samplesDirectory) ? _samplesDirectory : null;
        var filter = profile.Format switch
        {
            FileFormat.Csv => "CSV (*.csv;*.txt)|*.csv;*.txt|Все файлы (*.*)|*.*",
            FileFormat.Xlsx => "Excel (*.xlsx)|*.xlsx|Все файлы (*.*)|*.*",
            _ => "XML (*.xml)|*.xml|Все файлы (*.*)|*.*"
        };

        var files = _dialogs.OpenFiles(
            $"Проверка файла — профиль «{profile.Name}»",
            filter,
            initialDirectory);

        if (files.Length > 0)
        {
            await CheckFilesAsync(files);
        }
    }

    /// <summary>
    /// Проверка одного или нескольких файлов по выбранному профилю
    /// (используется диалогом и перетаскиванием файлов в область компонента).
    /// </summary>
    public async Task CheckFilesAsync(IEnumerable<string> paths)
    {
        if (IsBusy)
        {
            return;
        }

        var profile = SelectedProfile;
        if (profile is null)
        {
            _dialogs.ShowError("Проверка файла", "Не выбран профиль проверки. Выберите профиль в списке профилей.");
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
        var results = new List<ValidationResult>();

        try
        {
            foreach (var file in files)
            {
                StatusMessage = $"Проверка «{Path.GetFileName(file)}»…";
                results.Add(await _validationService.CheckFileAsync(file, profile.Id));
            }

            RefreshAll();

            var lastCompleted = results.LastOrDefault(r => r.Completed);
            if (lastCompleted is not null)
            {
                SelectedRun = Runs.FirstOrDefault(r => r.Id == lastCompleted.RunId) ?? SelectedRun;
            }

            var summary = string.Join("\n\n", results.Select(FormatResult));

            if (results.Any(r => r.Completed))
            {
                var passed = results.Count(r => r.Completed && r.Status == RunStatus.Passed);
                var warnings = results.Count(r => r.Completed && r.Status == RunStatus.PassedWithWarnings);
                var failed = results.Count(r => r.Completed && r.Status == RunStatus.Failed);
                var notCompleted = results.Count(r => !r.Completed);

                _dialogs.ShowInfo("Проверка завершена", summary);
                StatusMessage =
                    $"Проверено файлов: {files.Count} · пройдено: {passed} · с замечаниями: {warnings} · не пройдено: {failed}" +
                    (notCompleted > 0 ? $" · не выполнено: {notCompleted}" : string.Empty);
            }
            else
            {
                _dialogs.ShowError("Проверка не выполнена", summary);
                StatusMessage = "Проверка не выполнена";
            }
        }
        catch (Exception ex)
        {
            StatusMessage = "Ошибка проверки: " + ex.Message;
            _dialogs.ShowError("Ошибка проверки", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// Автоматическая проверка файлов без диалогов (вызывается хостом после импорта
    /// на вкладке «Импорт и обработка»). Профиль выбирается по формату файла:
    /// для выгрузки ОФД используется соответствующий встроенный профиль ОФД.
    /// </summary>
    public async Task<IReadOnlyList<ValidationResult>> CheckFilesSilentlyAsync(IEnumerable<string> paths)
    {
        var results = new List<ValidationResult>();
        if (IsBusy)
        {
            return results;
        }

        var files = paths
            .Where(p => !string.IsNullOrWhiteSpace(p) && File.Exists(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (files.Count == 0)
        {
            return results;
        }

        IsBusy = true;
        try
        {
            var profiles = _profileService.GetProfiles();

            foreach (var file in files)
            {
                StatusMessage = $"Проверка «{Path.GetFileName(file)}»…";
                var profile = ResolveProfileForFile(file, profiles);
                if (profile is null)
                {
                    results.Add(ValidationResult.Failed(
                        Path.GetFileName(file),
                        "Не найден профиль проверки для формата файла."));
                    continue;
                }

                results.Add(await _validationService.CheckFileAsync(file, profile.Id));
            }

            LoadProfiles();
            LoadRuns();

            var lastCompleted = results.LastOrDefault(r => r.Completed);
            if (lastCompleted is not null)
            {
                SelectedRun = Runs.FirstOrDefault(r => r.Id == lastCompleted.RunId) ?? SelectedRun;
            }

            var passed = results.Count(r => r.Completed && r.Status == RunStatus.Passed);
            var warnings = results.Count(r => r.Completed && r.Status == RunStatus.PassedWithWarnings);
            var failed = results.Count(r => !r.Completed || r.Status == RunStatus.Failed);
            StatusMessage =
                $"Проверено файлов: {files.Count} · пройдено: {passed} · с замечаниями: {warnings} · не пройдено: {failed}";
        }
        catch (Exception ex)
        {
            StatusMessage = "Ошибка проверки: " + ex.Message;
        }
        finally
        {
            IsBusy = false;
        }

        return results;
    }

    private static ValidationProfile? ResolveProfileForFile(string file, IReadOnlyList<ValidationProfile> profiles)
    {
        FileFormat format;
        try
        {
            format = FileFormatDetector.Detect(file);
        }
        catch
        {
            return null;
        }

        if (OfdExportDetector.IsOfdExport(file))
        {
            var ofdName = format switch
            {
                FileFormat.Csv => BuiltInProfiles.OfdCsvProfileName,
                FileFormat.Xlsx => BuiltInProfiles.OfdXlsxProfileName,
                _ => null
            };

            if (ofdName is not null)
            {
                var ofdProfile = profiles.FirstOrDefault(p =>
                    p.Format == format && p.Name.Equals(ofdName, StringComparison.OrdinalIgnoreCase));
                if (ofdProfile is not null)
                {
                    return ofdProfile;
                }
            }
        }

        return profiles.FirstOrDefault(p => p.Format == format && p.IsBuiltIn)
               ?? profiles.FirstOrDefault(p => p.Format == format);
    }

    private async Task AddDemoAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        StatusMessage = "Формирование демонстрационных файлов…";

        try
        {
            var results = await Task.Run(() => _demoGenerator.GenerateRandom(Environment.TickCount));

            RefreshAll();

            var lastCompleted = results.LastOrDefault(r => r.Completed);
            if (lastCompleted is not null)
            {
                SelectedRun = Runs.FirstOrDefault(r => r.Id == lastCompleted.RunId) ?? SelectedRun;
            }

            var text = string.Join("\n\n", results.Select(FormatResult));
            _dialogs.ShowInfo("Демо-данные", text);
            StatusMessage = $"Добавлены демо-проверки: {results.Count(r => r.Completed)} · файлы в «{_demoGenerator.DemoDirectory}»";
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

    private void DeleteSelectedRun()
    {
        var run = SelectedRun;
        if (run is null)
        {
            return;
        }

        var confirmed = _dialogs.Confirm(
            "Удаление проверки",
            $"Удалить проверку №{run.Id} файла «{run.FileName}» от {run.CheckedAtText}?\n\n" +
            $"Вместе с ней будут удалены её замечания ({run.ErrorsCount + run.WarningsCount}). Действие необратимо.");

        if (!confirmed)
        {
            return;
        }

        try
        {
            _validationService.DeleteRun(run.Id);
            SelectedRun = null;
            RefreshAll();
            StatusMessage = $"Проверка №{run.Id} «{run.FileName}» удалена.";
        }
        catch (Exception ex)
        {
            StatusMessage = "Не удалось удалить проверку: " + ex.Message;
            _dialogs.ShowError("Удаление проверки", ex.Message);
        }
    }

    private void ClearAll()
    {
        if (IsRunsEmpty)
        {
            return;
        }

        var confirmed = _dialogs.Confirm(
            "Очистка истории проверок",
            "Удалить все проверки и их замечания?\n\nПрофили и правила проверки останутся без изменений. Действие необратимо.");

        if (!confirmed)
        {
            return;
        }

        try
        {
            _validationService.ClearRuns();
            SelectedRun = null;
            RefreshAll();
            StatusMessage = "История проверок и замечания удалены.";
        }
        catch (Exception ex)
        {
            StatusMessage = "Не удалось очистить историю: " + ex.Message;
            _dialogs.ShowError("Очистка истории", ex.Message);
        }
    }

    private void ShowRunIssues()
    {
        if (SelectedRun is not null)
        {
            IssuesRequested?.Invoke();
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

    private static string FormatResult(ValidationResult result)
    {
        var icon = !result.Completed
            ? "✖"
            : result.Status switch
            {
                RunStatus.Passed => "✔",
                RunStatus.PassedWithWarnings => "⚠",
                _ => "✖"
            };

        var builder = new StringBuilder();
        builder.Append(icon).Append(' ').AppendLine(result.FileName);
        builder.Append(result.Message);

        if (result.Completed)
        {
            builder.AppendLine();
            builder.Append($"Записей: {result.TotalRecords} · без замечаний: {result.ValidRecords} · " +
                           $"с предупреждениями: {result.WarningRecords} · с ошибками: {result.ErrorRecords}");
        }

        return builder.ToString();
    }

    // ---------- Действия с профилями и правилами ----------

    private void OnRuleFlagsChanged(RuleItemViewModel item)
    {
        var profile = SelectedProfile;
        if (profile is null)
        {
            return;
        }

        if (profile.IsBuiltIn)
        {
            LoadProfiles(profile.Id);
            return;
        }

        try
        {
            item.Rule.IsRequired = item.IsRequired;
            item.Rule.IsEnabled = item.IsEnabled;
            _profileService.SetRuleFlags(item.RuleId, item.IsRequired, item.IsEnabled);
            OnPropertyChanged(nameof(SelectedProfileRulesSummary));
            StatusMessage =
                $"Правило «{item.Title}»: {(item.IsEnabled ? "включено" : "выключено")}, " +
                $"{(item.IsRequired ? "обязательное" : "необязательное")}.";
        }
        catch (Exception ex)
        {
            StatusMessage = "Не удалось изменить правило: " + ex.Message;
            _dialogs.ShowError("Правила проверки", ex.Message);
            LoadProfiles(profile.Id);
        }
    }

    private void DuplicateSelectedProfile()
    {
        var profile = SelectedProfile;
        if (profile is null)
        {
            return;
        }

        try
        {
            var copy = _profileService.DuplicateProfile(profile.Id);
            if (copy is null)
            {
                _dialogs.ShowError("Профили проверки", "Профиль не найден в базе данных.");
                return;
            }

            LoadProfiles(copy.Id);
            StatusMessage = $"Создана копия профиля: «{copy.Name}». Теперь её можно редактировать.";
        }
        catch (Exception ex)
        {
            StatusMessage = "Не удалось создать копию профиля: " + ex.Message;
            _dialogs.ShowError("Профили проверки", ex.Message);
        }
    }

    private void DeleteSelectedProfile()
    {
        var profile = SelectedProfile;
        if (profile is null)
        {
            return;
        }

        if (profile.IsBuiltIn)
        {
            ShowBuiltInWarning();
            return;
        }

        var confirmed = _dialogs.Confirm(
            "Удаление профиля",
            $"Удалить профиль «{profile.Name}»?\n\n" +
            "Правила профиля будут удалены. История проверок сохранится: в ней останется имя профиля, " +
            "но связь с профилем будет сброшена.");

        if (!confirmed)
        {
            return;
        }

        try
        {
            _profileService.DeleteProfile(profile.Id);
            LoadProfiles();
            StatusMessage = $"Профиль «{profile.Name}» удалён.";
        }
        catch (Exception ex)
        {
            StatusMessage = "Не удалось удалить профиль: " + ex.Message;
            _dialogs.ShowError("Профили проверки", ex.Message);
        }
    }

    private void AddRule()
    {
        var profile = SelectedProfile;
        if (profile is null)
        {
            return;
        }

        if (profile.IsBuiltIn)
        {
            ShowBuiltInWarning();
            return;
        }

        var draft = new ValidationRule
        {
            ProfileId = profile.Id,
            DataType = FieldDataType.String,
            IsRequired = false,
            IsEnabled = true
        };

        var edited = _dialogs.EditRule(draft, isNew: true);
        if (edited is null)
        {
            return;
        }

        try
        {
            var saved = _profileService.AddRule(profile.Id, edited);
            LoadProfiles(profile.Id);
            SelectedRule = Rules.FirstOrDefault(r => r.RuleId == saved.Id);
            StatusMessage = $"Правило «{saved.Title}» добавлено в профиль «{profile.Name}».";
        }
        catch (Exception ex)
        {
            StatusMessage = "Не удалось добавить правило: " + ex.Message;
            _dialogs.ShowError("Правила проверки", ex.Message);
        }
    }

    private void EditRule()
    {
        var item = SelectedRule;
        var profile = SelectedProfile;
        if (item is null || profile is null)
        {
            return;
        }

        if (profile.IsBuiltIn)
        {
            ShowBuiltInWarning();
            return;
        }

        var draft = item.Rule.Clone();
        draft.Id = item.RuleId;

        var edited = _dialogs.EditRule(draft, isNew: false);
        if (edited is null)
        {
            return;
        }

        edited.Id = item.RuleId;

        try
        {
            var saved = _profileService.UpdateRule(edited);
            LoadProfiles(profile.Id);
            SelectedRule = Rules.FirstOrDefault(r => r.RuleId == saved.Id);
            StatusMessage = $"Правило «{saved.Title}» сохранено.";
        }
        catch (Exception ex)
        {
            StatusMessage = "Не удалось сохранить правило: " + ex.Message;
            _dialogs.ShowError("Правила проверки", ex.Message);
        }
    }

    private void DeleteRule()
    {
        var item = SelectedRule;
        var profile = SelectedProfile;
        if (item is null || profile is null)
        {
            return;
        }

        if (profile.IsBuiltIn)
        {
            ShowBuiltInWarning();
            return;
        }

        var confirmed = _dialogs.Confirm(
            "Удаление правила",
            $"Удалить правило «{item.Title}» (поле «{item.FieldName}») из профиля «{profile.Name}»?");

        if (!confirmed)
        {
            return;
        }

        try
        {
            _profileService.DeleteRule(item.RuleId);
            LoadProfiles(profile.Id);
            StatusMessage = $"Правило «{item.Title}» удалено.";
        }
        catch (Exception ex)
        {
            StatusMessage = "Не удалось удалить правило: " + ex.Message;
            _dialogs.ShowError("Правила проверки", ex.Message);
        }
    }

    private void ShowBuiltInWarning()
    {
        _dialogs.ShowInfo(
            "Встроенный профиль",
            "Встроенный профиль защищён от изменений и удаления. Создайте его копию кнопкой «Дублировать» и редактируйте копию.");
    }

    private void RaiseProfileCommandStates()
    {
        DuplicateProfileCommand.RaiseCanExecuteChanged();
        DeleteProfileCommand.RaiseCanExecuteChanged();
        AddRuleCommand.RaiseCanExecuteChanged();
        EditRuleCommand.RaiseCanExecuteChanged();
        DeleteRuleCommand.RaiseCanExecuteChanged();
    }

    // ---------- Схема данных (из метаданных EF Core) ----------

    private void BuildSchema()
    {
        using var db = _factory.CreateDbContext();
        var model = db.Model;

        var descriptions = new Dictionary<string, (string Title, string Description)>
        {
            ["ValidationProfiles"] = ("Профили проверки", "Набор правил для файлов одного формата (Csv или Xml): имя, формат, элементы записей XML, описание и признак встроенного профиля."),
            ["ValidationRules"] = ("Правила проверки полей", "Поле, обязательность, тип данных, синонимы имён, ограничения длины, диапазон значений и шаблон регулярного выражения."),
            ["ValidationRuns"] = ("История проверок", "Один проверенный файл: формат, размер, SHA-256, профиль, сводка структуры, счётчики записей и замечаний, статус."),
            ["ValidationIssues"] = ("Замечания проверок", "Ошибки и предупреждения проверки: область, машиночитаемый код, запись, строка, поле, значение и текст.")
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
                var onDelete = foreignKey.DeleteBehavior switch
                {
                    DeleteBehavior.Cascade => "ON DELETE CASCADE",
                    DeleteBehavior.SetNull => "ON DELETE SET NULL",
                    _ => $"ON DELETE {foreignKey.DeleteBehavior}"
                };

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

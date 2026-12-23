using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FileCheck.App.ViewModels;
using FileCheck.Core.Models;

namespace FileCheck.App.Views;

/// <summary>
/// Представление компонента проверки файлов. Является <see cref="UserControl"/>,
/// поэтому встраивается в любое окно или контейнер CheckControl без собственного <c>App</c>.
/// </summary>
public partial class FileCheckView : UserControl
{
    private readonly FileCheckViewModel _viewModel;
    private bool _isSubscribed;

    public FileCheckView(FileCheckViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;

        // Подписка на события ViewModel живёт ровно столько, сколько представление загружено в хост.
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    /// <summary>ViewModel компонента (доступна хосту для дополнительной интеграции).</summary>
    public FileCheckViewModel ViewModel => _viewModel;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_isSubscribed)
        {
            return;
        }

        _viewModel.IssuesRequested += OnIssuesRequested;
        _isSubscribed = true;
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (!_isSubscribed)
        {
            return;
        }

        _viewModel.IssuesRequested -= OnIssuesRequested;
        _isSubscribed = false;
    }

    private void OnIssuesRequested()
    {
        MainTabs.SelectedIndex = 1;
    }

    private void RunsGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // Реагируем только на двойной клик по строке, а не по заголовку/полосе прокрутки.
        if (FindAncestor<DataGridRow>(e.OriginalSource as DependencyObject) is not { Item: ValidationRun run })
        {
            return;
        }

        _viewModel.SelectedRun = run;
        _viewModel.ShowRunIssuesCommand.Execute(null);
    }

    private void RulesGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        var source = e.OriginalSource as DependencyObject;

        // Клик по флажку не должен открывать диалог редактирования.
        if (FindAncestor<CheckBox>(source) is not null)
        {
            return;
        }

        if (FindAncestor<DataGridRow>(source) is not { Item: RuleItemViewModel item })
        {
            return;
        }

        _viewModel.SelectedRule = item;
        if (_viewModel.EditRuleCommand.CanExecute(null))
        {
            _viewModel.EditRuleCommand.Execute(null);
        }
    }

    private static T? FindAncestor<T>(DependencyObject? source)
        where T : DependencyObject
    {
        var current = source;
        while (current is not null && current is not T)
        {
            current = current is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }

        return current as T;
    }
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FiscalImport.App.ViewModels;
using FiscalImport.Core.Models;

namespace FiscalImport.App.Views;

/// <summary>
/// Представление компонента импорта фискальных чеков. Является <see cref="UserControl"/>,
/// поэтому встраивается в любое окно или контейнер CheckControl без собственного <c>App</c>.
/// </summary>
public partial class FiscalImportView : UserControl
{
    private readonly FiscalImportViewModel _viewModel;
    private bool _isSubscribed;

    public FiscalImportView(FiscalImportViewModel viewModel)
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
    public FiscalImportViewModel ViewModel => _viewModel;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_isSubscribed)
        {
            return;
        }

        _viewModel.RequisitesRequested += OnRequisitesRequested;
        _viewModel.ReceiptsRequested += OnReceiptsRequested;
        _isSubscribed = true;
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (!_isSubscribed)
        {
            return;
        }

        _viewModel.RequisitesRequested -= OnRequisitesRequested;
        _viewModel.ReceiptsRequested -= OnReceiptsRequested;
        _isSubscribed = false;
    }

    private void OnRequisitesRequested()
    {
        MainTabs.SelectedIndex = 2;
    }

    private void OnReceiptsRequested()
    {
        MainTabs.SelectedIndex = 1;
    }

    private void ReceiptsGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // Реагируем только на двойной клик по строке, а не по заголовку/полосе прокрутки.
        var source = e.OriginalSource as DependencyObject;
        while (source is not null && source is not DataGridRow)
        {
            source = VisualTreeHelper.GetParent(source);
        }

        if (source is DataGridRow { Item: Receipt receipt })
        {
            _viewModel.SelectedReceipt = receipt;
            _viewModel.OpenRequisitesCommand.Execute(null);
        }
    }
}

using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using TCleaner.App.ViewModels;

namespace TCleaner.App.Views;

public partial class ResultsView : UserControl
{
    public ResultsView()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is ResultsViewModel old)
                old.PropertyChanged -= OnModelChanged;
            if (e.NewValue is ResultsViewModel model)
                model.PropertyChanged += OnModelChanged;
        };
        Loaded += (_, _) =>
        {
            if (Model is { } model)
            {
                model.PropertyChanged -= OnModelChanged;
                model.PropertyChanged += OnModelChanged;
            }

            FocusInitialRow();
        };
        // После смены языка или раздела этот экран заменяется новым и не должен следить за данными.
        Unloaded += (_, _) =>
        {
            if (Model is { } model)
                model.PropertyChanged -= OnModelChanged;
        };
    }

    private ResultsViewModel? Model => DataContext as ResultsViewModel;

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ResultsViewModel.Rows))
            Dispatcher.BeginInvoke(FocusInitialRow, DispatcherPriority.Loaded);
    }

    /// <summary>Ставит фокус в список, чтобы по папкам можно было ходить с клавиатуры.</summary>
    private void FocusInitialRow()
    {
        CrumbScroll.ScrollToRightEnd();
        if (Model?.InitialRow is not { } row)
        {
            List.Focus();
            return;
        }

        List.SelectedItem = row;
        List.ScrollIntoView(row);
        List.UpdateLayout();
        (List.ItemContainerGenerator.ContainerFromItem(row) as UIElement)?.Focus();
    }

    private void OnRowClick(object sender, MouseButtonEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is ResultRow { Folder: { } folder })
            Model?.Open.Execute(folder);
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        // С Alt клавиша приходит как системная.
        var altLeft = e.Key == Key.System && e.SystemKey == Key.Left;
        if (e.Key == Key.Back || altLeft)
        {
            Model?.Up.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && e.OriginalSource is ListBoxItem { DataContext: ResultRow { Folder: { } folder } })
        {
            Model?.Open.Execute(folder);
            e.Handled = true;
        }
    }

    private void OnPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.XButton1)
        {
            Model?.Up.Execute(null);
            e.Handled = true;
        }
    }
}

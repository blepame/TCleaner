using System.Windows.Controls;

namespace TCleaner.App.Views;

public partial class ConfirmView : UserControl
{
    public ConfirmView()
    {
        InitializeComponent();
        // Случайный Enter не должен ничего удалять.
        Loaded += (_, _) => BackButton.Focus();
    }
}

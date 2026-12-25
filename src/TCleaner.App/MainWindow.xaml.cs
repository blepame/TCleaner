using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using TCleaner.App.ViewModels;
using TCleaner.App.Views;

namespace TCleaner.App;

public partial class MainWindow : Window
{
    private const int UseImmersiveDarkMode = 20;

    public MainWindow()
    {
        InitializeComponent();
        Content = new MainView();
        ((MainViewModel)DataContext).LanguageChanged += () => Content = new MainView();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        // Тёмный заголовок окна. Старые версии Windows 10 вернут ошибку, и заголовок останется обычным.
        var enabled = 1;
        _ = DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, UseImmersiveDarkMode, ref enabled, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
}

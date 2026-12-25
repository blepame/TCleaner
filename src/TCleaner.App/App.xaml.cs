using System.Windows;
using TCleaner.Core;

namespace TCleaner.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        AppLanguage.Current = LanguageStore.Load();
        base.OnStartup(e);
    }
}

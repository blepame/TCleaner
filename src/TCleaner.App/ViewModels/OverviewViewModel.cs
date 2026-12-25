using System.IO;
using TCleaner.Core;

namespace TCleaner.App.ViewModels;

/// <summary>Раздел «Обзор»: выбор диска, сканирование, результаты.</summary>
public sealed class OverviewViewModel : ObservableObject
{
    private object _page;

    public OverviewViewModel()
    {
        _page = new StartViewModel(StartScan);
    }

    public object Page
    {
        get => _page;
        private set => Set(ref _page, value);
    }

    private void ShowStart(string? message = null) => Page = new StartViewModel(StartScan, message);

    private async void StartScan(string path)
    {
        using var scan = new ScanViewModel(path);
        Page = scan;
        try
        {
            var result = await scan.RunAsync();
            Page = new ResultsViewModel(result, () => ShowStart(), () => StartScan(path));
        }
        catch (OperationCanceledException)
        {
            ShowStart();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ShowStart(e.Message);
        }
    }
}

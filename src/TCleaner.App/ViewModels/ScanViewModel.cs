using System.Diagnostics;
using System.IO;
using System.Windows.Input;
using System.Windows.Threading;
using TCleaner.Core;

namespace TCleaner.App.ViewModels;

public sealed class ScanViewModel : ObservableObject, IDisposable
{
    private readonly ScanProgress _progress = new();
    private readonly CancellationTokenSource _cancellation = new();
    private readonly DispatcherTimer _timer;
    private readonly Stopwatch _stopwatch = Stopwatch.StartNew();
    private readonly long _expectedBytes;

    private string _sizeText = SizeFormatter.Format(0);
    private string _detailsText = "";
    private string _currentPath = "";
    private double _percent;

    public ScanViewModel(string path)
    {
        Path = path;
        _expectedBytes = GetUsedSpace(path);
        Cancel = new Command(_cancellation.Cancel);
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(100), DispatcherPriority.Normal, (_, _) => Refresh(), Dispatcher.CurrentDispatcher);
        Refresh();
    }

    public string Path { get; }

    public string Title => Strings.Scanning(Path);

    /// <summary>У отдельной папки размер заранее неизвестен, поэтому и процент показать нельзя.</summary>
    public bool IsIndeterminate => _expectedBytes == 0;

    public string SizeText { get => _sizeText; private set => Set(ref _sizeText, value); }

    public string DetailsText { get => _detailsText; private set => Set(ref _detailsText, value); }

    public string CurrentPath { get => _currentPath; private set => Set(ref _currentPath, value); }

    public double Percent { get => _percent; private set => Set(ref _percent, value); }

    public ICommand Cancel { get; }

    public Task<ScanResult> RunAsync() => DiskScanner.ScanAsync(Path, _progress, _cancellation.Token);

    public void Dispose()
    {
        _timer.Stop();
        _cancellation.Dispose();
    }

    private void Refresh()
    {
        SizeText = SizeFormatter.Format(_progress.Bytes);
        DetailsText = Strings.ScanDetails(_progress.Files, _stopwatch.Elapsed);
        CurrentPath = _progress.CurrentPath;
        if (_expectedBytes > 0)
            Percent = Math.Min(99, 100.0 * _progress.Bytes / _expectedBytes);
    }

    private static long GetUsedSpace(string path)
    {
        if (System.IO.Path.GetPathRoot(path) != path)
            return 0;
        try
        {
            var drive = new DriveInfo(path);
            return drive.TotalSize - drive.TotalFreeSpace;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return 0;
        }
    }
}

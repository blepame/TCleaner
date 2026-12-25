using System.Windows.Threading;
using TCleaner.Core;
using TCleaner.Core.Duplicates;
using TCleaner.Core.Junk;

namespace TCleaner.App.ViewModels;

/// <summary>Раздел «Дубликаты»: выбор папок, поиск, список, подтверждение, перенос в корзину, отчёт.</summary>
public sealed class DuplicatesViewModel : ObservableObject
{
    private readonly Action _recycled;
    private readonly DuplicateScanner _scanner;
    private readonly DuplicateCleaner _cleaner;
    private readonly DuplicateStartViewModel _start;
    private object _page;

    /// <param name="recycled">Вызывается после переноса файлов в корзину.</param>
    /// <param name="protectedPaths">Этот и следующие параметры нужны для проверки на тестовых папках.</param>
    public DuplicatesViewModel(Action recycled, ProtectedPaths? protectedPaths = null, IRecycler? recycler = null, TimeProvider? time = null, IEnumerable<string>? folders = null)
    {
        _recycled = recycled;
        _scanner = new DuplicateScanner(protectedPaths, time);
        _cleaner = new DuplicateCleaner(recycler, protectedPaths, time);
        _start = new DuplicateStartViewModel(_scanner, folders ?? PersonalFolders.Get(), Find);
        _page = _start;
    }

    public object Page
    {
        get => _page;
        private set => Set(ref _page, value);
    }

    private async void Find(IReadOnlyList<string> folders)
    {
        var progress = new DuplicateProgress();
        using var cancellation = new CancellationTokenSource();
        var busy = new BusyViewModel(() => Strings.SearchingDuplicates, cancellation.Cancel);
        Page = busy;
        var timer = StartTimer(() =>
        {
            var total = progress.BytesToCompare;
            busy.Report(
                total == 0 ? "" : SizeFormatter.Format(progress.ComparedBytes),
                total == 0 ? Strings.FilesViewed(progress.Files) : Strings.Comparing(total),
                total == 0 ? null : Math.Min(100, 100.0 * progress.ComparedBytes / total));
        });
        try
        {
            ShowResults(new DuplicateResultsViewModel(await _scanner.ScanAsync(folders, progress, cancellation.Token), Confirm, ShowStart));
        }
        catch (OperationCanceledException)
        {
            ShowStart();
        }
        finally
        {
            timer.Stop();
        }
    }

    private void ShowStart() => Page = _start;

    private void ShowResults(DuplicateResultsViewModel results) => Page = results;

    private void Confirm(DuplicateResultsViewModel results)
    {
        var copies = results.SelectedCopies.Sum(s => s.ToRecycle.Count);
        var emptyFiles = results.SelectedEmpty.Count(i => !i.IsFolder);
        var emptyFolders = results.SelectedEmpty.Count - emptyFiles;
        Page = new ConfirmViewModel(
            () => Strings.ToBinQuestion,
            () => Strings.ToBinNote,
            () => Strings.ToBin,
            GetLines,
            () => Recycle(results),
            () => ShowResults(results));

        IReadOnlyList<Line> GetLines()
        {
            var lines = new List<Line>();
            if (copies > 0)
                lines.Add(new Line(Strings.Labeled(Strings.Duplicates, SizeFormatter.FormatCount(copies)), SizeFormatter.Format(results.SelectedSize)));
            if (emptyFiles > 0)
                lines.Add(new Line(Strings.EmptyFiles, SizeFormatter.FormatCount(emptyFiles)));
            if (emptyFolders > 0)
                lines.Add(new Line(Strings.EmptyFolders, SizeFormatter.FormatCount(emptyFolders)));
            return lines;
        }
    }

    private async void Recycle(DuplicateResultsViewModel results)
    {
        var progress = new CleanProgress();
        using var cancellation = new CancellationTokenSource();
        var busy = new BusyViewModel(() => Strings.MovingToBin, cancellation.Cancel);
        Page = busy;
        var timer = StartTimer(() => busy.Report(SizeFormatter.Format(progress.FreedBytes), Strings.Moved(progress.Files)));

        var report = await _cleaner.CleanAsync(results.SelectedCopies, results.SelectedEmpty, progress, cancellation.Token);

        timer.Stop();
        if (report.RecycledCount > 0)
            _recycled();
        Page = new DoneViewModel(
            () => Strings.MovedToBin,
            report.RecycledBytes,
            () => Strings.RecycleSummary(report.RecycledCount, report.WasCancelled),
            () => [.. report.Kept.Select(k => new Line(System.IO.Path.GetFileName(k.Path), Describe(k.Reason)))],
            ShowStart);
    }

    private static DispatcherTimer StartTimer(Action tick) =>
        new(TimeSpan.FromMilliseconds(100), DispatcherPriority.Normal, (_, _) => tick(), Dispatcher.CurrentDispatcher);

    private static string Describe(KeepReason reason) => reason switch
    {
        KeepReason.InUse => Strings.InUse,
        KeepReason.Changed => Strings.ChangedAfterSearch,
        KeepReason.LastCopy => Strings.LastCopy,
        KeepReason.TooLarge => Strings.TooLargeForBin,
        KeepReason.NoRecycleBin => Strings.NoRecycleBin,
        KeepReason.Protected => Strings.SystemFolder,
        _ => Strings.NoAccess,
    };
}

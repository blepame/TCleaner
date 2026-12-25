using System.Windows.Input;
using System.Windows.Threading;
using TCleaner.Core;
using TCleaner.Core.Junk;

namespace TCleaner.App.ViewModels;

/// <summary>Раздел «Мусор»: поиск, список, подтверждение, удаление, отчёт.</summary>
public sealed class JunkViewModel : ObservableObject
{
    private readonly SystemPaths _paths;
    private readonly IRecycleBin _recycleBin;
    private readonly TimeProvider _time;
    private object _page = new BusyViewModel(() => Strings.SearchingJunk);
    private bool _isScanned;

    /// <summary>Параметры нужны для проверки на тестовых папках; обычно берутся настоящие.</summary>
    public JunkViewModel(SystemPaths? paths = null, IRecycleBin? recycleBin = null, TimeProvider? time = null)
    {
        _paths = paths ?? SystemPaths.Current;
        _recycleBin = recycleBin ?? new ShellRecycleBin();
        _time = time ?? TimeProvider.System;
    }

    public object Page
    {
        get => _page;
        private set => Set(ref _page, value);
    }

    public void EnsureScanned()
    {
        if (!_isScanned)
            Scan();
    }

    /// <summary>Содержимое корзины изменилось: при следующем открытии раздела список надо составить заново.</summary>
    public void Invalidate()
    {
        if (Page is not BusyViewModel)
            _isScanned = false;
    }

    private async void Scan()
    {
        _isScanned = true;
        Page = new BusyViewModel(() => Strings.SearchingJunk);
        var rows = await Task.Run(async () =>
        {
            var results = await new JunkScanner(_time).ScanAsync(JunkCatalog.Create(_paths));
            var running = results.SelectMany(r => r.Items).Select(i => i.Location.ProcessName).OfType<string>().Distinct()
                .Where(JunkCleaner.IsProcessRunning).ToHashSet();
            return results.Select(r => new JunkCategoryRow(r, running)).Append(new JunkCategoryRow(_recycleBin.Query())).ToList();
        });
        ShowList(new JunkListViewModel(rows, OpenCategory, Confirm, Scan));
    }

    private void ShowList(JunkListViewModel list) => Page = list;

    private void OpenCategory(JunkListViewModel list, JunkCategoryRow category)
    {
        if (category.RecycleBin is not null)
            Explorer.OpenRecycleBin();
        else
            Page = new JunkDetailsViewModel(category, () => ShowList(list));
    }

    private void Confirm(JunkListViewModel list)
    {
        var categories = list.Categories.Where(c => c.HasSelection).ToList();
        Page = new ConfirmViewModel(
            () => Strings.DeleteQuestion(categories.Sum(c => c.SelectedSize)),
            () => Strings.DeleteNote,
            () => Strings.Delete,
            () => [.. categories.Select(c => new Line(c.IsChecked == null ? Strings.Partly(c.Title) : c.Title, SizeFormatter.Format(c.SelectedSize)))],
            () => Clean(categories),
            () => ShowList(list));
    }

    private async void Clean(IReadOnlyList<JunkCategoryRow> categories)
    {
        var progress = new CleanProgress();
        using var cancellation = new CancellationTokenSource();
        Page = new BusyViewModel(() => Strings.Cleaning, cancellation.Cancel);
        var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(100), DispatcherPriority.Normal,
            (_, _) => (Page as BusyViewModel)?.Report(SizeFormatter.Format(progress.FreedBytes), Strings.DeletedFiles(progress.Files)), Dispatcher.CurrentDispatcher);

        var items = categories.SelectMany(c => c.Items).Where(i => i.IsChecked).Select(i => i.Item).ToList();
        var report = await new JunkCleaner(_time).CleanAsync(items, progress, cancellation.Token);

        var binFreed = 0L;
        SkipReason? binProblem = null;
        if (!report.WasCancelled && categories.Select(c => c.RecycleBin).OfType<RecycleBinState>().ToList() is [var expected])
            (binFreed, binProblem) = await Task.Run(() => RecycleBinCleaner.Empty(_recycleBin, expected));

        timer.Stop();
        Page = new DoneViewModel(
            () => Strings.Freed,
            report.FreedBytes + binFreed,
            () => Strings.CleanSummary(report.DeletedFileCount, binFreed > 0, report.WasCancelled),
            () =>
            [
                .. report.Skipped.Select(s => new Line(s.Item.Title, Describe(s))),
                .. binProblem is { } problem ? [new Line(Strings.RecycleBin, problem == SkipReason.Changed ? Strings.BinChanged : Strings.BinFailed)] : Array.Empty<Line>(),
            ],
            Scan);
    }

    private static string Describe(SkippedItem skipped) => skipped.Reason switch
    {
        SkipReason.InUse => Strings.InUse,
        SkipReason.AppRunning => Strings.CloseFirst(skipped.Item.Location.AppName),
        SkipReason.Changed => Strings.ChangedAfterCheck,
        SkipReason.Unsafe => Strings.LinkInside,
        _ => Strings.NoAccess,
    };
}

public sealed class JunkListViewModel : ObservableObject
{
    private bool _canClean;

    public JunkListViewModel(IReadOnlyList<JunkCategoryRow> categories, Action<JunkListViewModel, JunkCategoryRow> open, Action<JunkListViewModel> clean, Action rescan)
    {
        Categories = categories;
        Open = new Command(row => { if (row is JunkCategoryRow { CanOpen: true } category) open(this, category); });
        Clean = new Command(() => { if (CanClean) clean(this); });
        Rescan = new Command(rescan);
        foreach (var category in categories)
            category.SelectionChanged += Refresh;
        Refresh();
    }

    public IReadOnlyList<JunkCategoryRow> Categories { get; }

    public string SelectedText => SizeFormatter.Format(Categories.Sum(c => c.SelectedSize));

    public bool CanClean { get => _canClean; private set => Set(ref _canClean, value); }

    public ICommand Open { get; }

    public ICommand Clean { get; }

    public ICommand Rescan { get; }

    private void Refresh()
    {
        OnPropertyChanged(nameof(SelectedText));
        CanClean = Categories.Any(c => c.HasSelection);
    }
}

public sealed class JunkDetailsViewModel(JunkCategoryRow category, Action back)
{
    public JunkCategoryRow Category { get; } = category;

    public ICommand Back { get; } = new Command(back);

    public ICommand Reveal { get; } = new Command(path => { if (path is string text) Explorer.Reveal(text); });
}

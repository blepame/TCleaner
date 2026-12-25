using System.Windows.Input;
using TCleaner.Core;

namespace TCleaner.App.ViewModels;

// Строки и звенья пути — классы, а не record: WPF сравнивает элементы списков через Equals и при
// совпадении значений теряет их для экранных дикторов.

/// <summary>Строка списка: папка, крупный файл или сумма всех мелких файлов (у неё нет пути).</summary>
public sealed class ResultRow(string name, long size, double percent, FolderNode? folder, string? path, int smallFileCount = 0)
{
    public string Name => smallFileCount > 0 ? Strings.SmallFiles(smallFileCount) : name;

    public long Size { get; } = size;

    public double Percent { get; } = percent;

    public FolderNode? Folder { get; } = folder;

    public string? Path { get; } = path;

    public bool IsFolder => Folder is not null;

    public bool HasPath => Path is not null;

    public string SizeText => SizeFormatter.Format(Size);

    public string PercentText => Strings.Percent(Percent);

    public string? Note => Folder?.IsUnreadable == true ? Strings.NoAccess : null;

    // Это имя произносят экранные дикторы.
    public override string ToString() => $"{Name}, {SizeText}";
}

public sealed class Crumb(string name, FolderNode folder, bool isFirst)
{
    public string Name { get; } = name;

    public FolderNode Folder { get; } = folder;

    public bool IsFirst { get; } = isFirst;
}

public sealed class ResultsViewModel : ObservableObject
{
    private readonly ScanResult _result;
    private FolderNode _current;
    private IReadOnlyList<ResultRow> _rows = [];
    private IReadOnlyList<Crumb> _crumbs = [];

    public ResultsViewModel(ScanResult result, Action showStart, Action rescan)
    {
        _result = result;
        _current = result.Root;
        ShowStart = new Command(showStart);
        Rescan = new Command(rescan);
        Open = new Command(folder => { if (folder is FolderNode node) Show(node); });
        Up = new Command(() => { if (_current.Parent is { } parent) Show(parent, _current); });
        Reveal = new Command(path => { if (path is string text) Explorer.Reveal(text); });
        Show(_current);
    }

    public string Summary => Strings.ScanSummary(
        _result.Root.TotalFileCount, _result.Root.TotalFolderCount, _result.Elapsed, _result.UnreadableFolderCount);

    public IReadOnlyList<ResultRow> Rows { get => _rows; private set => Set(ref _rows, value); }

    public IReadOnlyList<Crumb> Crumbs { get => _crumbs; private set => Set(ref _crumbs, value); }

    public string TotalText => SizeFormatter.Format(_current.TotalSize);

    /// <summary>Строка, которую надо выделить после перехода: при возврате это папка, из которой вышли.</summary>
    public ResultRow? InitialRow { get; private set; }

    public ICommand ShowStart { get; }

    public ICommand Rescan { get; }

    public ICommand Open { get; }

    public ICommand Up { get; }

    public ICommand Reveal { get; }

    private void Show(FolderNode folder, FolderNode? cameFrom = null)
    {
        _current = folder;
        var path = folder.FullPath;
        var rows = new List<ResultRow>(folder.Folders.Count + folder.LargeFiles.Count + 1);
        rows.AddRange(folder.Folders.Select(f => new ResultRow(f.Name, f.TotalSize, PercentOf(f.TotalSize), f, System.IO.Path.Combine(path, f.Name))));
        rows.AddRange(folder.LargeFiles.Select(f => new ResultRow(f.Name, f.Size, PercentOf(f.Size), null, System.IO.Path.Combine(path, f.Name))));

        var smallCount = folder.OwnFileCount - folder.LargeFiles.Count;
        if (smallCount > 0)
        {
            var smallSize = folder.OwnSize - folder.LargeFiles.Sum(f => f.Size);
            rows.Add(new ResultRow("", smallSize, PercentOf(smallSize), null, null, smallCount));
        }

        rows = [.. rows.OrderByDescending(r => r.Size)];
        InitialRow = rows.FirstOrDefault(r => cameFrom is not null && r.Folder == cameFrom) ?? rows.FirstOrDefault();

        var crumbs = new List<Crumb>();
        for (var node = folder; node is not null; node = node.Parent)
            crumbs.Insert(0, new Crumb(node.Name.TrimEnd('\\'), node, node.Parent is null));

        Crumbs = crumbs;
        OnPropertyChanged(nameof(TotalText));
        Rows = rows;

        double PercentOf(long size) => folder.TotalSize == 0 ? 0 : 100.0 * size / folder.TotalSize;
    }
}

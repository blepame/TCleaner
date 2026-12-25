using System.IO;
using System.Windows.Input;
using TCleaner.Core;
using TCleaner.Core.Duplicates;

namespace TCleaner.App.ViewModels;

/// <summary>Заголовок группы одинаковых файлов.</summary>
public sealed class DuplicateHeader(DuplicateGroup group)
{
    public string Title { get; } = Path.GetFileName(group.Files[0].Path);

    public string Details => Strings.Copies(group.Files.Count, group.FileSize);

    public override string ToString() => $"{Title}, {Details}";
}

/// <summary>Строка с галочкой: копия файла либо пустой файл или папка.</summary>
public sealed class DuplicateRow : ObservableObject
{
    private readonly IReadOnlyList<DuplicateRow>? _group;
    private bool _isChecked;

    public DuplicateRow(DuplicateFile file, IReadOnlyList<DuplicateRow> group)
        : this(file.Path)
    {
        File = file;
        _group = group;
    }

    public DuplicateRow(EmptyItem item)
        : this(item.Path)
    {
        Empty = item;
    }

    private DuplicateRow(string path)
    {
        FullPath = path;
        Name = Path.GetFileName(path);
        Folder = Path.GetDirectoryName(path) ?? "";
    }

    public string FullPath { get; }

    public string Name { get; }

    public string Folder { get; }

    public string DateText => File?.LastWriteTime.ToString("d", AppLanguage.Culture) ?? "";

    public DuplicateFile? File { get; }

    public EmptyItem? Empty { get; }

    /// <summary>Последнюю неотмеченную копию отметить нельзя: одна должна остаться.</summary>
    public bool IsAvailable => IsChecked || _group is null || _group.Count(r => !r.IsChecked) > 1;

    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            if (value && !IsAvailable)
                return;
            Set(ref _isChecked, value);
            foreach (var row in _group ?? [])
                row.OnPropertyChanged(nameof(IsAvailable));
        }
    }

    public override string ToString() => FullPath;
}

public sealed class DuplicateResultsViewModel : ObservableObject
{
    private readonly List<(DuplicateGroup Group, List<DuplicateRow> Rows)> _groups = [];
    private readonly DuplicateScanResult _result;
    private readonly List<DuplicateRow> _emptyFiles;
    private readonly List<DuplicateRow> _emptyFolders;
    private readonly List<object> _duplicateRows = [];
    private IReadOnlyList<object> _rows;
    private bool _canRecycle;
    private bool _isUpdating;

    public DuplicateResultsViewModel(DuplicateScanResult result, Action<DuplicateResultsViewModel> recycle, Action back)
    {
        foreach (var group in result.Groups)
        {
            var rows = new List<DuplicateRow>();
            rows.AddRange(group.Files.Select(f => new DuplicateRow(f, rows)));
            _groups.Add((group, rows));
            _duplicateRows.Add(new DuplicateHeader(group));
            _duplicateRows.AddRange(rows);
        }

        _emptyFiles = [.. result.EmptyFiles.Select(i => new DuplicateRow(i))];
        _emptyFolders = [.. result.EmptyFolders.Select(i => new DuplicateRow(i))];
        _rows = _duplicateRows;
        foreach (var row in AllRows)
            row.PropertyChanged += (_, e) => { if (!_isUpdating && e.PropertyName == nameof(DuplicateRow.IsChecked)) Refresh(); };

        _result = result;
        Mark = new Command(() => MarkVisible(true));
        Unmark = new Command(() => MarkVisible(false));
        Recycle = new Command(() => { if (CanRecycle) recycle(this); });
        Back = new Command(back);
        Reveal = new Command(path => { if (path is string text) Explorer.Reveal(text); });
        Refresh();
    }

    public string DuplicatesTitle => Strings.Labeled(Strings.Duplicates, SizeFormatter.Format(_result.Groups.Sum(g => g.WastedSize)));

    public string EmptyFilesTitle => Strings.Labeled(Strings.EmptyFiles, SizeFormatter.FormatCount(_emptyFiles.Count));

    public string EmptyFoldersTitle => Strings.Labeled(Strings.EmptyFolders, SizeFormatter.FormatCount(_emptyFolders.Count));

    public string Unreadable => _result.UnreadableCount > 0 ? Strings.Unreadable(_result.UnreadableCount) : "";

    public IReadOnlyList<object> Rows
    {
        get => _rows;
        private set
        {
            Set(ref _rows, value);
            OnPropertyChanged(nameof(MarkText));
        }
    }

    public bool ShowDuplicates { get => Rows == _duplicateRows; set { if (value) Rows = _duplicateRows; } }

    public bool ShowEmptyFiles { get => Rows == _emptyFiles; set { if (value) Rows = _emptyFiles; } }

    public bool ShowEmptyFolders { get => Rows == _emptyFolders; set { if (value) Rows = _emptyFolders; } }

    /// <summary>Среди дубликатов отмечается всё, кроме самого старого файла в каждой группе.</summary>
    public string MarkText => ShowDuplicates ? Strings.MarkExtra : Strings.MarkAll;

    public string SelectedText => SizeFormatter.Format(SelectedSize);

    public bool CanRecycle { get => _canRecycle; private set => Set(ref _canRecycle, value); }

    public ICommand Mark { get; }

    public ICommand Unmark { get; }

    public ICommand Recycle { get; }

    public ICommand Back { get; }

    public ICommand Reveal { get; }

    public IReadOnlyList<DuplicateSelection> SelectedCopies =>
    [
        .. _groups.Select(g => new DuplicateSelection(g.Group, [.. g.Rows.Where(r => r.IsChecked).Select(r => r.File!)]))
            .Where(s => s.ToRecycle.Count > 0),
    ];

    public IReadOnlyList<EmptyItem> SelectedEmpty => [.. _emptyFiles.Concat(_emptyFolders).Where(r => r.IsChecked).Select(r => r.Empty!)];

    public long SelectedSize => _groups.Sum(g => g.Group.FileSize * g.Rows.Count(r => r.IsChecked));

    private IEnumerable<DuplicateRow> AllRows => _groups.SelectMany(g => g.Rows).Concat(_emptyFiles).Concat(_emptyFolders);

    private void MarkVisible(bool isChecked)
    {
        _isUpdating = true;
        foreach (var row in Rows.OfType<DuplicateRow>())
            row.IsChecked = false;
        if (isChecked && ShowDuplicates)
        {
            // Самый старый файл в группе стоит первым.
            foreach (var row in _groups.SelectMany(g => g.Rows.Skip(1)))
                row.IsChecked = true;
        }
        else if (isChecked)
        {
            foreach (var row in Rows.OfType<DuplicateRow>())
                row.IsChecked = true;
        }

        _isUpdating = false;
        Refresh();
    }

    private void Refresh()
    {
        OnPropertyChanged(nameof(SelectedText));
        CanRecycle = AllRows.Any(r => r.IsChecked);
    }
}

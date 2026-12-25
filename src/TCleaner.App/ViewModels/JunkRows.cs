using TCleaner.Core;
using TCleaner.Core.Junk;

namespace TCleaner.App.ViewModels;

public sealed class JunkItemRow : ObservableObject
{
    private bool _isChecked;

    public JunkItemRow(JunkItem item, bool isAppRunning)
    {
        Item = item;
        IsAvailable = !isAppRunning;
        _isChecked = IsAvailable;
    }

    public JunkItem Item { get; }

    public string Title => Item.Title;

    public string SizeText => SizeFormatter.Format(Item.Size);

    public string? Note => IsAvailable ? null : Strings.AppIsRunning(Item.Location.AppName);

    public bool IsAvailable { get; }

    public bool IsChecked
    {
        get => _isChecked;
        set => Set(ref _isChecked, value && IsAvailable);
    }

    public override string ToString() => $"{Title}, {SizeText}";
}

/// <summary>Строка категории. Корзина — тоже строка, но без списка файлов: её показывает Проводник.</summary>
public sealed class JunkCategoryRow : ObservableObject
{
    private readonly JunkScanResult? _result;
    private bool? _isChecked;
    private bool _isUpdating;

    public JunkCategoryRow(JunkScanResult result, IReadOnlySet<string> runningProcesses)
    {
        _result = result;
        Size = result.Size;
        Items = [.. result.Items.Select(i => new JunkItemRow(i, i.Location.ProcessName is { } name && runningProcesses.Contains(name)))];
        IsAvailable = Items.Any(i => i.IsAvailable);

        foreach (var item in Items)
            item.PropertyChanged += (_, _) => { if (!_isUpdating) UpdateFromItems(); };
        UpdateFromItems();
    }

    public JunkCategoryRow(RecycleBinState recycleBin)
    {
        Size = recycleBin.Size;
        Items = [];
        RecycleBin = recycleBin;
        IsAvailable = recycleBin.ItemCount > 0;
        _isChecked = false; // вдруг захочется что-то вернуть
    }

    public string Title => _result?.Category.Title.ToString() ?? Strings.RecycleBin;

    public string OpenText => Strings.OpenCategory(Title);

    public string Description => _result?.Category.Description.ToString() ?? Strings.RecycleBinNote;

    public string? Note
    {
        get
        {
            if (_result is null)
                return null;
            var running = Items.Where(i => !i.IsAvailable).Select(i => i.Item.Location.AppName).Distinct().ToList();
            var note = Strings.Join(
                running.Count > 0 ? Strings.CloseToClean(string.Join(", ", running)) : null,
                _result.RecentItemCount > 0 ? Strings.RecentSkipped(_result.RecentItemCount) : null,
                _result.UnreadableLocations.Count > 0 ? Strings.AdminOnly : null);
            return note.Length > 0 ? note : null;
        }
    }

    public long Size { get; }

    public string SizeText => SizeFormatter.Format(Size);

    public IReadOnlyList<JunkItemRow> Items { get; }

    public RecycleBinState? RecycleBin { get; }

    public bool IsAvailable { get; }

    public bool CanOpen => Items.Count > 0 || RecycleBin is { ItemCount: > 0 };

    /// <summary>null — выбрана только часть пунктов.</summary>
    public bool? IsChecked
    {
        get => _isChecked;
        set
        {
            _isUpdating = true;
            foreach (var item in Items)
                item.IsChecked = value == true;
            _isUpdating = false;

            if (RecycleBin is null)
                UpdateFromItems();
            else
                Set(ref _isChecked, value == true);
        }
    }

    public long SelectedSize => RecycleBin is null
        ? Items.Where(i => i.IsChecked).Sum(i => i.Item.Size)
        : IsChecked == true ? Size : 0;

    public bool HasSelection => IsChecked != false;

    public override string ToString() => $"{Title}, {SizeText}";

    /// <summary>Выбор мог измениться, даже если общая галочка осталась прежней.</summary>
    public event Action? SelectionChanged;

    private void UpdateFromItems()
    {
        var available = Items.Count(i => i.IsAvailable);
        var selected = Items.Count(i => i.IsChecked);
        bool? state = selected == 0 ? false : selected == available ? true : null;
        Set(ref _isChecked, state, nameof(IsChecked));
        SelectionChanged?.Invoke();
    }

    protected override void OnPropertyChanged(string? name)
    {
        base.OnPropertyChanged(name);
        if (RecycleBin is not null)
            SelectionChanged?.Invoke();
    }
}

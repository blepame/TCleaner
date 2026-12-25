using System.Collections.ObjectModel;
using System.Windows.Input;
using Microsoft.Win32;
using TCleaner.Core;
using TCleaner.Core.Duplicates;

namespace TCleaner.App.ViewModels;

public sealed class FolderChoice(string path) : ObservableObject
{
    private bool _isChecked = true;

    public string Path { get; } = path;

    public bool IsChecked { get => _isChecked; set => Set(ref _isChecked, value); }
}

public sealed class DuplicateStartViewModel : ObservableObject
{
    private readonly DuplicateScanner _scanner;
    private bool _isRejected;
    private bool _canFind;

    public DuplicateStartViewModel(DuplicateScanner scanner, IEnumerable<string> folders, Action<IReadOnlyList<string>> find)
    {
        _scanner = scanner;
        foreach (var folder in folders)
            Add(folder);
        SetRejected(false);

        Find = new Command(() => find([.. Folders.Where(f => f.IsChecked).Select(f => f.Path)]));
        AddFolder = new Command(() =>
        {
            var dialog = new OpenFolderDialog { Title = Strings.AddFolderTitle };
            if (dialog.ShowDialog() == true)
                Add(dialog.FolderName);
        });
    }

    public ObservableCollection<FolderChoice> Folders { get; } = [];

    public string? Message => _isRejected ? Strings.FolderRejected : null;

    public bool CanFind { get => _canFind; private set => Set(ref _canFind, value); }

    public ICommand Find { get; }

    public ICommand AddFolder { get; }

    public void Add(string path)
    {
        if (_scanner.ResolveRoot(path) is not { } folder)
        {
            SetRejected(true);
            return;
        }

        SetRejected(false);
        if (Folders.FirstOrDefault(f => f.Path.Equals(folder, StringComparison.OrdinalIgnoreCase)) is { } existing)
        {
            existing.IsChecked = true;
            return;
        }

        var choice = new FolderChoice(folder);
        choice.PropertyChanged += (_, _) => Refresh();
        Folders.Add(choice);
        Refresh();
    }

    private void SetRejected(bool isRejected)
    {
        _isRejected = isRejected;
        OnPropertyChanged(nameof(Message));
    }

    private void Refresh() => CanFind = Folders.Any(f => f.IsChecked);
}

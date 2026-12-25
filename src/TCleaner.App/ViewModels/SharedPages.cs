using System.Windows.Input;
using TCleaner.Core;

namespace TCleaner.App.ViewModels;

// Тексты передаются функциями: после смены языка экран читает их заново.

public sealed record Line(string Title, string Value);

/// <summary>Экран ожидания: и для поиска, и для удаления.</summary>
public sealed class BusyViewModel(Func<string> title, Action? stop = null) : ObservableObject
{
    private string _sizeText = "";
    private string _detailsText = "";
    private double _percent;
    private bool _isIndeterminate = true;

    public string Title => title();

    public bool CanStop { get; } = stop is not null;

    public ICommand Stop { get; } = new Command(() => stop?.Invoke());

    public string SizeText { get => _sizeText; private set => Set(ref _sizeText, value); }

    public string DetailsText { get => _detailsText; private set => Set(ref _detailsText, value); }

    public double Percent { get => _percent; private set => Set(ref _percent, value); }

    public bool IsIndeterminate { get => _isIndeterminate; private set => Set(ref _isIndeterminate, value); }

    public void Report(string sizeText, string detailsText, double? percent = null)
    {
        SizeText = sizeText;
        DetailsText = detailsText;
        IsIndeterminate = percent is null;
        Percent = percent ?? 0;
    }
}

public sealed class ConfirmViewModel(
    Func<string> title, Func<string> note, Func<string> actionText, Func<IReadOnlyList<Line>> lines, Action confirm, Action back)
{
    public string Title => title();

    public string Note => note();

    public string ActionText => actionText();

    public IReadOnlyList<Line> Lines => lines();

    public ICommand Confirm { get; } = new Command(confirm);

    public ICommand Back { get; } = new Command(back);
}

public sealed class DoneViewModel(Func<string> caption, long size, Func<string> details, Func<IReadOnlyList<Line>> skipped, Action finish)
{
    public string Caption => caption();

    public string SizeText => SizeFormatter.Format(size);

    public string DetailsText => details();

    public IReadOnlyList<Line> Skipped => skipped();

    public bool HasSkipped => Skipped.Count > 0;

    public ICommand Finish { get; } = new Command(finish);
}

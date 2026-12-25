using TCleaner.Core;

namespace TCleaner.App.ViewModels;

/// <summary>Переключает разделы. Каждый раздел помнит своё состояние.</summary>
public sealed class MainViewModel : ObservableObject
{
    private readonly OverviewViewModel _overview = new();
    private readonly JunkViewModel _junk = new();
    private readonly DuplicatesViewModel _duplicates;
    private object _section;

    public MainViewModel()
    {
        _duplicates = new DuplicatesViewModel(_junk.Invalidate);
        _section = _overview;
    }

    public object Section
    {
        get => _section;
        private set => Set(ref _section, value);
    }

    public bool IsOverview
    {
        get => _section == _overview;
        set { if (value) Section = _overview; }
    }

    public bool IsJunk
    {
        get => _section == _junk;
        set
        {
            if (!value)
                return;
            Section = _junk;
            _junk.EnsureScanned();
        }
    }

    public bool IsDuplicates
    {
        get => _section == _duplicates;
        set { if (value) Section = _duplicates; }
    }

    public bool IsRussian { get => AppLanguage.Current == Language.Russian; set { if (value) SetLanguage(Language.Russian); } }

    public bool IsEnglish { get => AppLanguage.Current == Language.English; set { if (value) SetLanguage(Language.English); } }

    /// <summary>Окно в ответ строит экран заново, и все тексты читаются уже на новом языке.</summary>
    public event Action? LanguageChanged;

    private void SetLanguage(Language language)
    {
        if (AppLanguage.Current == language)
            return;
        AppLanguage.Current = language;
        LanguageStore.Save(language);
        LanguageChanged?.Invoke();
    }
}

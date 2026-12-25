using System.Globalization;

namespace TCleaner.Core;

public enum Language
{
    Russian,
    English,
}

/// <summary>Текущий язык программы.</summary>
public static class AppLanguage
{
    private static readonly CultureInfo RussianCulture = CultureInfo.GetCultureInfo("ru-RU");
    private static readonly CultureInfo EnglishCulture = CultureInfo.GetCultureInfo("en-US");

    public static Language Current { get; set; } = Default;

    /// <summary>Русский, если интерфейс Windows на русском, иначе английский.</summary>
    public static Language Default =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ru" ? Language.Russian : Language.English;

    /// <summary>Правила записи чисел: «1 234,5» по-русски и «1,234.5» по-английски.</summary>
    public static CultureInfo Culture => Current == Language.Russian ? RussianCulture : EnglishCulture;
}

/// <summary>Текст на обоих языках. Нужный выбирается в момент показа, а не создания.</summary>
public sealed record LocalizedText(string Russian, string English)
{
    /// <summary>Для названий, которые не переводятся.</summary>
    public static implicit operator LocalizedText(string text) => new(text, text);

    public override string ToString() => AppLanguage.Current == Language.Russian ? Russian : English;
}

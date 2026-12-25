using Microsoft.Win32;
using TCleaner.Core;

namespace TCleaner.App;

/// <summary>Помнит выбранный язык. Это единственная настройка, поэтому отдельный файл ради неё не нужен.</summary>
internal static class LanguageStore
{
    private const string Key = @"Software\TCleaner";
    private const string Value = "Language";

    public static Language Load()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(Key);
            return Enum.TryParse<Language>(key?.GetValue(Value) as string, out var language) && Enum.IsDefined(language)
                ? language
                : AppLanguage.Default;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException)
        {
            return AppLanguage.Default;
        }
    }

    public static void Save(Language language)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(Key);
            key.SetValue(Value, language.ToString());
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException)
        {
            // Не сохранилось — в следующий раз язык снова определится по Windows.
        }
    }
}

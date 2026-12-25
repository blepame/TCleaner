namespace TCleaner.Core.Junk;

public enum JunkGrouping
{
    /// <summary>Каждый файл или папка внутри — отдельный пункт списка.</summary>
    EachEntry,

    /// <summary>Всё содержимое — один пункт: удаляется целиком или не удаляется вовсе.</summary>
    Whole,
}

/// <summary>
/// Место, отведённое системой или программой под временные данные.
/// Удалять разрешено только содержимое таких мест, сама папка всегда остаётся.
/// </summary>
public sealed record JunkLocation(string Root, LocalizedText Title, JunkGrouping Grouping)
{
    /// <summary>Пункт пропускается, если в нём есть хоть один файл новее этого срока.</summary>
    public TimeSpan MinAge { get; init; }

    /// <summary>Если задано, берутся только подходящие по имени файлы самой папки, без вложенных.</summary>
    public string? FilePattern { get; init; }

    /// <summary>Программа-владелец. Пока она запущена, удалять нельзя.</summary>
    public LocalizedText? AppName { get; init; }

    public string? ProcessName { get; init; }
}

public sealed record JunkCategory(LocalizedText Title, LocalizedText Description, IReadOnlyList<JunkLocation> Locations);

/// <summary>Базовые папки Windows. В тестах подменяются временными.</summary>
public sealed record SystemPaths(string LocalAppData, string ProgramData, string Windows)
{
    // Переменная TEMP намеренно не используется: в ней может оказаться что угодно, вплоть до корня диска.
    public static SystemPaths Current { get; } = new(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.Windows));
}

/// <summary>Белый список: единственное место в программе, где решается, что считать мусором.</summary>
public static class JunkCatalog
{
    private static readonly TimeSpan TwoDays = TimeSpan.FromDays(2);

    private static readonly (LocalizedText Name, string Process, string Folder)[] ChromiumBrowsers =
    [
        ("Google Chrome", "chrome", @"Google\Chrome\User Data"),
        ("Microsoft Edge", "msedge", @"Microsoft\Edge\User Data"),
        (new("Яндекс Браузер", "Yandex Browser"), "browser", @"Yandex\YandexBrowser\User Data"),
        ("Brave", "brave", @"BraveSoftware\Brave-Browser\User Data"),
        ("Vivaldi", "vivaldi", @"Vivaldi\User Data"),
        ("Opera", "opera", @"Opera Software\Opera Stable"),
        ("Opera GX", "opera", @"Opera Software\Opera GX Stable"),
    ];

    // Рядом лежат Cookies, History, Login Data и другие нужные данные, поэтому папки названы поимённо.
    private static readonly (string Folder, LocalizedText Title)[] ChromiumCaches =
    [
        ("Cache", new("страницы и картинки", "pages and images")),
        ("Code Cache", new("скрипты сайтов", "site scripts")),
        ("GPUCache", new("графика", "graphics")),
    ];

    public static IReadOnlyList<JunkCategory> Create(SystemPaths paths)
    {
        return
        [
            new JunkCategory(new("Временные файлы", "Temporary files"), new("Остатки работы программ и установщиков старше двух дней", "Leftovers of programs and installers older than two days"),
            [
                new JunkLocation(Path.Combine(paths.LocalAppData, "Temp"), new("Временные файлы пользователя", "User temporary files"), JunkGrouping.EachEntry) { MinAge = TwoDays },
                new JunkLocation(Path.Combine(paths.Windows, "Temp"), new("Временные файлы Windows", "Windows temporary files"), JunkGrouping.EachEntry) { MinAge = TwoDays },
            ]),
            new JunkCategory(new("Кэш браузеров", "Browser cache"), new("Без паролей, cookies, истории и закладок", "Passwords, cookies, history and bookmarks are not touched"),
                [.. GetChromiumCaches(paths), .. GetFirefoxCaches(paths)]),
            new JunkCategory(new("Миниатюры", "Thumbnails"), new("Windows создаст их заново. Часто заняты Проводником, тогда останутся на месте", "Windows will recreate them. Often in use by File Explorer, then they stay in place"),
            [
                new JunkLocation(Path.Combine(paths.LocalAppData, @"Microsoft\Windows\Explorer"), new("Кэш эскизов Проводника", "File Explorer thumbnail cache"), JunkGrouping.Whole)
                    { FilePattern = "thumbcache_*.db" },
            ]),
            new JunkCategory(new("Отчёты об ошибках", "Error reports"), new("Нужны только для разбора сбоев программ", "Only needed to investigate program crashes"),
            [
                new JunkLocation(Path.Combine(paths.LocalAppData, "CrashDumps"), new("Дампы сбоев", "Crash dumps"), JunkGrouping.EachEntry) { MinAge = TwoDays },
                .. new[] { paths.LocalAppData, paths.ProgramData }.SelectMany(root => new[] { "ReportArchive", "ReportQueue" }
                    .Select(folder => new JunkLocation(Path.Combine(root, @"Microsoft\Windows\WER", folder), new("Отчёты Windows", "Windows reports"), JunkGrouping.EachEntry) { MinAge = TwoDays })),
            ]),
        ];
    }

    private static IEnumerable<JunkLocation> GetChromiumCaches(SystemPaths paths)
    {
        foreach (var (name, process, folder) in ChromiumBrowsers)
        {
            var userData = Path.Combine(paths.LocalAppData, folder);
            // У Opera профиль — сама папка данных, у остальных браузеров профили лежат внутри.
            var profiles = GetSubfolders(userData)
                .Where(p => Path.GetFileName(p) is "Default" or "Guest Profile" || Path.GetFileName(p).StartsWith("Profile ", StringComparison.Ordinal));
            if (process == "opera")
                profiles = profiles.Prepend(userData);

            foreach (var profile in profiles)
            {
                var profileName = Path.GetFileName(profile);
                var suffix = profile == userData || profileName == "Default" ? "" : $" ({profileName})";
                foreach (var (cache, title) in ChromiumCaches)
                {
                    yield return new JunkLocation(Path.Combine(profile, cache), new($"{name.Russian}{suffix}: {title.Russian}", $"{name.English}{suffix}: {title.English}"), JunkGrouping.Whole)
                        { AppName = name, ProcessName = process };
                }
            }
        }
    }

    private static IEnumerable<JunkLocation> GetFirefoxCaches(SystemPaths paths) =>
        GetSubfolders(Path.Combine(paths.LocalAppData, @"Mozilla\Firefox\Profiles"))
            .Select(profile => new JunkLocation(Path.Combine(profile, "cache2"), new($"Firefox ({Path.GetFileName(profile)}): страницы и картинки", $"Firefox ({Path.GetFileName(profile)}): pages and images"), JunkGrouping.Whole)
                { AppName = "Firefox", ProcessName = "firefox" });

    private static string[] GetSubfolders(string path)
    {
        try
        {
            return Directory.Exists(path) ? Directory.GetDirectories(path) : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}

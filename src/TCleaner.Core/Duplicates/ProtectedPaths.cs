namespace TCleaner.Core.Duplicates;

/// <summary>Папки, где дубликаты и пустые файлы нужны системе или программам. Туда поиск не заходит.</summary>
public sealed class ProtectedPaths(IEnumerable<string> roots)
{
    private readonly string[] _roots = [.. roots.Where(r => !string.IsNullOrEmpty(r)).Select(r => Path.TrimEndingDirectorySeparator(r))];

    public static ProtectedPaths Current { get; } = new(new[]
    {
        Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        Environment.GetEnvironmentVariable("ProgramW6432") ?? "",
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        // Local и Roaming лежат в одной папке AppData.
        Path.GetDirectoryName(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)) ?? "",
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
    });

    public bool Contains(string path) => _roots.Any(root =>
        path.StartsWith(root, StringComparison.OrdinalIgnoreCase)
        && (path.Length == root.Length || path[root.Length] == '\\'));

    /// <summary>Папки, которые пропускаются по имени на любом диске.</summary>
    internal static bool IsSkippedName(ReadOnlySpan<char> name) =>
        name.StartsWith(".")
        || name.Equals("AppData", StringComparison.OrdinalIgnoreCase)
        || name.Equals("steamapps", StringComparison.OrdinalIgnoreCase)
        || name.Equals("node_modules", StringComparison.OrdinalIgnoreCase);
}

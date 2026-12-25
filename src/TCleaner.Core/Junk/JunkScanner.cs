using System.IO.Enumeration;

namespace TCleaner.Core.Junk;

public readonly record struct JunkFile(string Path, long Size);

/// <summary>Пункт списка. Удаляется целиком или не удаляется вовсе.</summary>
public sealed class JunkItem(JunkLocation location, string path, IReadOnlyList<JunkFile> files, IReadOnlyList<string> folders)
{
    public JunkLocation Location { get; } = location;

    /// <summary>Файл или папка; для <see cref="JunkGrouping.Whole"/> — сама папка места.</summary>
    public string Path { get; } = path;

    public string Title => Location.Grouping == JunkGrouping.Whole ? Location.Title.ToString() : System.IO.Path.GetFileName(Path);

    public IReadOnlyList<JunkFile> Files { get; } = files;

    /// <summary>Папки, которые опустеют после удаления, в порядке от внешних к вложенным.</summary>
    public IReadOnlyList<string> Folders { get; } = folders;

    public long Size { get; } = files.Sum(f => f.Size);
}

public sealed record JunkScanResult(JunkCategory Category, IReadOnlyList<JunkItem> Items)
{
    /// <summary>Места, которые существуют, но не читаются без прав администратора.</summary>
    public IReadOnlyList<JunkLocation> UnreadableLocations { get; init; } = [];

    /// <summary>Сколько пунктов пропущено, потому что внутри есть недавние файлы.</summary>
    public int RecentItemCount { get; init; }

    public long Size => Items.Sum(i => i.Size);
}

/// <summary>Составляет список мусора. Ничего не удаляет и не открывает сами файлы.</summary>
public sealed class JunkScanner(TimeProvider? time = null)
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public Task<IReadOnlyList<JunkScanResult>> ScanAsync(
        IReadOnlyList<JunkCategory> categories, CancellationToken cancellationToken = default) =>
        Task.Run<IReadOnlyList<JunkScanResult>>(() =>
            [.. categories.AsParallel().AsOrdered().WithCancellation(cancellationToken).Select(c => Scan(c, cancellationToken))], cancellationToken);

    private JunkScanResult Scan(JunkCategory category, CancellationToken cancellationToken)
    {
        using var reader = new DirectoryReader();
        var items = new List<JunkItem>();
        var unreadable = new List<JunkLocation>();
        var recent = 0;

        foreach (var location in category.Locations)
        {
            // Папку-ссылку пропускаем: она может вести к нужным файлам в другом месте.
            var root = new DirectoryInfo(location.Root);
            if (!root.Exists || (root.Attributes & FileAttributes.ReparsePoint) != 0)
                continue;

            if (location.Grouping == JunkGrouping.Whole)
            {
                Add(location, ReadFolder(reader, location, location.Root));
                continue;
            }

            var entries = new Listing(location.Root, null, GetCutoff(location));
            if (!reader.Read(location.Root, ref entries))
            {
                unreadable.Add(location);
                continue;
            }

            recent += entries.RecentCount;
            items.AddRange(entries.Files.Select(file => new JunkItem(location, file.Path, [file], [])));
            foreach (var folder in entries.Folders)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Add(null, ReadFolder(reader, location, folder));
            }
        }

        return new JunkScanResult(category, [.. items.OrderByDescending(i => i.Size)])
        {
            UnreadableLocations = unreadable,
            RecentItemCount = recent,
        };

        void Add(JunkLocation? wholeLocation, FolderReading reading)
        {
            if (reading.Item is { Files.Count: > 0 } item)
                items.Add(item);
            else if (reading.HasRecentFiles)
                recent++;
            else if (reading.IsUnreadable && wholeLocation is not null)
                unreadable.Add(wholeLocation);
        }
    }

    internal readonly record struct FolderReading(JunkItem? Item, bool HasRecentFiles = false, bool IsUnreadable = false);

    /// <summary>Собирает все файлы папки в один пункт либо сообщает, почему трогать её нельзя.</summary>
    internal FolderReading ReadFolder(DirectoryReader reader, JunkLocation location, string path)
    {
        var files = new List<JunkFile>();
        var folders = new List<string> { path };
        for (var i = 0; i < folders.Count; i++)
        {
            var listing = new Listing(folders[i], location.FilePattern, GetCutoff(location));
            if (!reader.Read(folders[i], ref listing))
                return new FolderReading(null, IsUnreadable: true);
            if (listing.RecentCount > 0)
                return new FolderReading(null, HasRecentFiles: true);

            files.AddRange(listing.Files);
            folders.AddRange(listing.Folders);
        }

        return new FolderReading(new JunkItem(location, path, files, folders));
    }

    /// <summary>Файлы новее этого момента (в формате FILETIME) считаются недавними.</summary>
    internal long GetCutoff(JunkLocation location) =>
        location.MinAge == TimeSpan.Zero ? long.MaxValue : (_time.GetUtcNow() - location.MinAge).ToFileTime();

    /// <summary>
    /// Самое позднее из времён файла. Одной даты изменения мало: у только что распакованного
    /// архива она может быть многолетней давности.
    /// </summary>
    internal static long GetLatestTime(long created, long written, long changed) =>
        Math.Max(created, Math.Max(written, changed));

    private struct Listing(string folder, string? pattern, long cutoff) : IEntryVisitor
    {
        public readonly List<JunkFile> Files = [];
        public readonly List<string> Folders = [];
        public int RecentCount;

        public void Visit(in NativeMethods.FullDirInfo info, ReadOnlySpan<char> name)
        {
            // Любые ссылки, в том числе облачные файлы, остаются на месте.
            if ((info.FileAttributes & NativeMethods.AttributeReparsePoint) != 0)
                return;

            var isFolder = (info.FileAttributes & NativeMethods.AttributeDirectory) != 0;
            if (pattern is not null && (isFolder || !FileSystemName.MatchesSimpleExpression(pattern, name)))
                return;

            // Даты папок тоже важны: у перенесённой сюда старой папки даты файлов внутри не меняются.
            if (GetLatestTime(info.CreationTime, info.LastWriteTime, info.ChangeTime) > cutoff)
                RecentCount++;
            else if (isFolder)
                Folders.Add(System.IO.Path.Join(folder, name));
            else
                Files.Add(new JunkFile(System.IO.Path.Join(folder, name), info.AllocationSize));
        }
    }
}

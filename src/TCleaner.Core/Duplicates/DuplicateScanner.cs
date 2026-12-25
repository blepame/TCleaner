using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;
using TCleaner.Core.Junk;

namespace TCleaner.Core.Duplicates;

/// <summary>
/// Ищет одинаковые файлы, пустые файлы и пустые папки. Файлы только читаются.
/// Одинаковыми считаются файлы, у которых совпало всё содержимое (SHA-256), а не имя или дата.
/// </summary>
public sealed class DuplicateScanner(ProtectedPaths? protectedPaths = null, TimeProvider? time = null)
{
    /// <summary>Файлы мельче места почти не занимают, а список засоряют.</summary>
    public const long MinFileSize = 4096;

    private const int HeadSize = 64 * 1024;
    private const int ReadSize = 1024 * 1024;

    // Больше потоков обычному диску только мешает: головка мечется между файлами.
    private static readonly int ReaderCount = Math.Min(4, Environment.ProcessorCount);

    private static readonly TimeSpan MinEmptyAge = TimeSpan.FromDays(2);

    private readonly ProtectedPaths _protected = protectedPaths ?? ProtectedPaths.Current;
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    /// <summary>Настоящий путь папки без ссылок и сокращений; null, если папка недоступна или защищена.</summary>
    public string? ResolveRoot(string path)
    {
        using var handle = NativeMethods.CreateFile(
            NativeMethods.ToExtendedPath(Path.GetFullPath(path)), NativeMethods.FileReadAttributes, NativeMethods.ShareAll, 0,
            NativeMethods.OpenExisting, NativeMethods.BackupSemantics, 0);
        if (handle.IsInvalid || SafeDelete.GetFinalPath(handle) is not { } final)
            return null;

        var resolved = FromExtendedPath(final);
        return _protected.Contains(Path.TrimEndingDirectorySeparator(resolved)) ? null : resolved;
    }

    public Task<DuplicateScanResult> ScanAsync(
        IReadOnlyList<string> folders, DuplicateProgress? progress = null, CancellationToken cancellationToken = default) =>
        Task.Run(() => Scan(folders, progress ?? new DuplicateProgress(), cancellationToken), cancellationToken);

    private DuplicateScanResult Scan(IReadOnlyList<string> folders, DuplicateProgress progress, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        var walk = new Walk();
        using (var reader = new DirectoryReader())
        {
            foreach (var root in RemoveNested(folders.Select(ResolveRoot).OfType<string>()))
                ReadTree(reader, root, walk, progress, cancellationToken);
        }

        var unreadable = walk.UnreadableCount;
        var groups = FindDuplicates(walk.Files, progress, ref unreadable, cancellationToken);
        return new DuplicateScanResult(groups, Sort(walk.EmptyFiles), Sort(walk.EmptyFolders))
        {
            UnreadableCount = unreadable,
            Elapsed = stopwatch.Elapsed,
        };

        static List<EmptyItem> Sort(List<EmptyItem> items) => [.. items.OrderBy(i => i.Path, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>Если выбраны и папка, и её подпапка, файлы не должны попасть в список дважды.</summary>
    private static List<string> RemoveNested(IEnumerable<string> roots)
    {
        var result = new List<string>();
        foreach (var root in roots.OrderBy(r => r.Length))
        {
            if (!result.Any(r => root.Equals(r, StringComparison.OrdinalIgnoreCase)
                                 || root.StartsWith(r.EndsWith('\\') ? r : r + "\\", StringComparison.OrdinalIgnoreCase)))
                result.Add(root);
        }

        return result;
    }

    private void ReadTree(DirectoryReader reader, string root, Walk walk, DuplicateProgress progress, CancellationToken cancellationToken)
    {
        var cutoff = GetCutoff();
        var tree = new List<TreeNode> { new(root, null) };
        for (var i = 0; i < tree.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var node = tree[i];
            var listing = new Listing(node.Path, cutoff);
            if (!reader.Read(node.Path, ref listing))
            {
                walk.UnreadableCount++;
                node.HasContent = true;
                continue;
            }

            // Внутри программы или проекта с Git одинаковые и пустые файлы лежат не случайно.
            // На саму выбранную папку правило не действует: в «Загрузках» бывают и exe, и dll.
            if (node.Parent is not null && (listing.HasGit || listing is { HasExe: true, HasDll: true }))
            {
                node.HasContent = true;
                continue;
            }

            node.HasContent |= listing.HasContent;
            progress.AddFiles(listing.FileCount);
            walk.Files.AddRange(listing.Files);
            walk.EmptyFiles.AddRange(listing.EmptyFiles.Select(p => new EmptyItem(p, false)));
            foreach (var (path, isRecent) in listing.Folders)
            {
                if (_protected.Contains(path))
                    node.HasContent = true;
                else
                    tree.Add(new TreeNode(path, node) { HasContent = isRecent });
            }
        }

        // Дочерние папки всегда стоят после родительских, поэтому обратный порядок идёт снизу вверх.
        for (var i = tree.Count - 1; i > 0; i--)
        {
            if (tree[i].HasContent)
                tree[i].Parent!.HasContent = true;
        }

        // Из вложенных друг в друга пустых папок показываем только внешнюю. Выбранную папку не предлагаем.
        tree[0].HasContent = true;
        walk.EmptyFolders.AddRange(tree.Where(n => !n.HasContent && n.Parent!.HasContent).Select(n => new EmptyItem(n.Path, true)));
    }

    /// <summary>Проверяет прямо перед удалением, что внутри папки по-прежнему нет ни одного файла.</summary>
    internal bool IsEmptyFolder(DirectoryReader reader, string path)
    {
        var folders = new List<string> { path };
        for (var i = 0; i < folders.Count; i++)
        {
            var listing = new Listing(folders[i], GetCutoff());
            if (!reader.Read(folders[i], ref listing) || listing.HasContent || listing.Folders.Any(f => f.IsRecent))
                return false;
            folders.AddRange(listing.Folders.Select(f => f.Path));
        }

        return true;
    }

    internal long GetCutoff() => (_time.GetUtcNow() - MinEmptyAge).ToFileTime();

    private static List<DuplicateGroup> FindDuplicates(List<FoundFile> files, DuplicateProgress progress, ref int unreadable, CancellationToken cancellationToken)
    {
        // Разный размер — точно разное содержимое. Читать приходится только совпавшие по размеру.
        var sameSize = files.GroupBy(f => f.Length).Where(g => g.Count() > 1).SelectMany(g => g).ToList();
        var heads = HashAll(sameSize, HeadSize, null, ref unreadable, cancellationToken);
        var sameHead = Regroup(heads);

        var large = sameHead.Where(g => g[0].File.Length > HeadSize).SelectMany(g => g).Select(h => h.File).ToList();
        progress.SetTotal(Math.Max(1, large.Sum(f => f.Length)));
        var full = HashAll(large, long.MaxValue, progress, ref unreadable, cancellationToken);

        return
        [
            .. sameHead.Where(g => g[0].File.Length <= HeadSize).Concat(Regroup(full))
                .Select(g => new DuplicateGroup(g[0].File.Length,
                [
                    .. g.OrderBy(h => Math.Min(h.Result.Created, h.Result.Written)).ThenBy(h => h.File.Path.Length).ThenBy(h => h.File.Path, StringComparer.Ordinal)
                        .Select(h => h.Result),
                ]))
                .OrderByDescending(g => g.WastedSize),
        ];

        // Разные имена одного файла (жёсткие ссылки) копиями не считаются: места они не занимают.
        static List<List<Hashed>> Regroup(IEnumerable<Hashed> hashed) =>
            [.. hashed.GroupBy(h => (h.File.Length, h.Hash)).Select(g => g.DistinctBy(h => h.Result.Id).ToList()).Where(g => g.Count > 1)];
    }

    private static List<Hashed> HashAll(List<FoundFile> files, long limit, DuplicateProgress? progress, ref int unreadable, CancellationToken cancellationToken)
    {
        var results = new ConcurrentBag<Hashed>();
        var failed = 0;
        Parallel.ForEach(files, new ParallelOptions { MaxDegreeOfParallelism = ReaderCount, CancellationToken = cancellationToken }, file =>
        {
            if (Hash(file, limit, progress, cancellationToken) is { } hashed)
                results.Add(hashed);
            else
                Interlocked.Increment(ref failed);
        });
        unreadable += failed;
        return [.. results];
    }

    private static Hashed? Hash(FoundFile file, long limit, DuplicateProgress? progress, CancellationToken cancellationToken)
    {
        using var handle = NativeMethods.CreateFile(
            NativeMethods.ToExtendedPath(file.Path), NativeMethods.FileReadData | NativeMethods.FileReadAttributes, NativeMethods.ShareAll, 0,
            NativeMethods.OpenExisting, NativeMethods.OpenReparsePoint | NativeMethods.OpenNoRecall | NativeMethods.SequentialScan, 0);
        if (FileState.Read(handle) is not { } before || before.IsLink || before.Length != file.Length)
            return null;

        var buffer = ArrayPool<byte>.Shared.Rent(ReadSize);
        try
        {
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var end = Math.Min(limit, file.Length);
            for (long offset = 0; offset < end;)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var read = RandomAccess.Read(handle, buffer.AsSpan(0, (int)Math.Min(ReadSize, end - offset)), offset);
                if (read == 0)
                    return null; // файл укоротили, пока мы его читали
                sha.AppendData(buffer, 0, read);
                offset += read;
                progress?.AddCompared(read);
            }

            // Если файл изменили во время чтения, хеш не соответствует ни старому, ни новому содержимому.
            if (FileState.Read(handle) is not { } after || after != before)
                return null;
            return new Hashed(file, Convert.ToHexString(sha.GetHashAndReset()), new DuplicateFile(file.Path, before.Id, before.Created, before.Written));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static string FromExtendedPath(string path)
    {
        if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
            return @"\\" + path[8..];
        return path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path[4..] : path;
    }

    private readonly record struct FoundFile(string Path, long Length);

    private sealed record Hashed(FoundFile File, string Hash, DuplicateFile Result);

    private sealed class Walk
    {
        public readonly List<FoundFile> Files = [];
        public readonly List<EmptyItem> EmptyFiles = [];
        public readonly List<EmptyItem> EmptyFolders = [];
        public int UnreadableCount;
    }

    private sealed class TreeNode(string path, TreeNode? parent)
    {
        public string Path { get; } = path;

        public TreeNode? Parent { get; } = parent;

        /// <summary>Внутри есть что-то, кроме пустых папок, или мы не можем знать этого точно.</summary>
        public bool HasContent;
    }

    private struct Listing(string folder, long cutoff) : IEntryVisitor
    {
        private const uint HiddenOrSystem = NativeMethods.AttributeHidden | NativeMethods.AttributeSystem;

        // Файл хранится в облаке: чтение вызвало бы загрузку.
        private const uint CloudOnly = NativeMethods.AttributeOffline | NativeMethods.AttributeRecallOnOpen | NativeMethods.AttributeRecallOnDataAccess;

        public readonly List<FoundFile> Files = [];
        public readonly List<string> EmptyFiles = [];
        public readonly List<(string Path, bool IsRecent)> Folders = [];
        public int FileCount;
        public bool HasContent;
        public bool HasGit;
        public bool HasExe;
        public bool HasDll;

        public void Visit(in NativeMethods.FullDirInfo info, ReadOnlySpan<char> name)
        {
            var isFolder = (info.FileAttributes & NativeMethods.AttributeDirectory) != 0;
            // В рабочих копиях Git (worktree) .git — это файл, а не папка.
            HasGit |= name.Equals(".git", StringComparison.OrdinalIgnoreCase);
            if (!isFolder)
            {
                FileCount++;
                HasContent = true;
                HasExe |= name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
                HasDll |= name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);
            }

            var isLink = (info.FileAttributes & NativeMethods.AttributeReparsePoint) != 0
                         && (!isFolder || (info.ReparseTag & NativeMethods.NameSurrogateBit) != 0);
            if (isLink || (info.FileAttributes & (HiddenOrSystem | CloudOnly)) != 0 || (isFolder && ProtectedPaths.IsSkippedName(name)))
            {
                HasContent = true;
                return;
            }

            var isRecent = JunkScanner.GetLatestTime(info.CreationTime, info.LastWriteTime, info.ChangeTime) > cutoff;
            var path = Path.Join(folder, name);
            if (isFolder)
                Folders.Add((path, isRecent));
            else if (info.EndOfFile >= MinFileSize)
                Files.Add(new FoundFile(path, info.EndOfFile));
            else if (info.EndOfFile == 0 && !isRecent && !IsMarker(name))
                EmptyFiles.Add(path);
        }

        /// <summary>Пустые файлы, важные самим своим существованием: .gitkeep, .nomedia, __init__.py.</summary>
        private static bool IsMarker(ReadOnlySpan<char> name) =>
            name.StartsWith(".") || name.Equals("__init__.py", StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>Свойства открытого файла, по которым видно, что это всё тот же неизменённый файл.</summary>
internal readonly record struct FileState(NativeMethods.FileId Id, long Length, long Created, long Written, bool IsLink)
{
    public static unsafe FileState? Read(SafeFileHandle handle)
    {
        NativeMethods.FileId id;
        NativeMethods.StandardInfo standard;
        if (handle.IsInvalid
            || !SafeDelete.GetBasicInfo(handle, out var basic)
            || (basic.FileAttributes & NativeMethods.AttributeDirectory) != 0
            || !NativeMethods.GetFileInformationByHandleEx(handle, NativeMethods.FileStandardInfo, &standard, (uint)sizeof(NativeMethods.StandardInfo))
            || !NativeMethods.GetFileInformationByHandleEx(handle, NativeMethods.FileIdInfo, &id, (uint)sizeof(NativeMethods.FileId)))
            return null;
        return new FileState(id, standard.EndOfFile, basic.CreationTime, basic.LastWriteTime, (basic.FileAttributes & NativeMethods.AttributeReparsePoint) != 0);
    }
}

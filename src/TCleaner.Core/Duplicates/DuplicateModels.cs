namespace TCleaner.Core.Duplicates;

public sealed class DuplicateFile
{
    internal DuplicateFile(string path, NativeMethods.FileId id, long created, long written)
    {
        Path = path;
        Id = id;
        Created = created;
        Written = written;
    }

    public string Path { get; }

    public DateTime LastWriteTime => DateTime.FromFileTime(Written);

    internal NativeMethods.FileId Id { get; }

    internal long Created { get; }

    internal long Written { get; }
}

/// <summary>Файлы с полностью одинаковым содержимым. Первым стоит самый старый: скорее всего, это оригинал.</summary>
public sealed record DuplicateGroup(long FileSize, IReadOnlyList<DuplicateFile> Files)
{
    /// <summary>Сколько освободится, если оставить одну копию.</summary>
    public long WastedSize => FileSize * (Files.Count - 1);
}

public sealed record EmptyItem(string Path, bool IsFolder);

public sealed record DuplicateScanResult(IReadOnlyList<DuplicateGroup> Groups, IReadOnlyList<EmptyItem> EmptyFiles, IReadOnlyList<EmptyItem> EmptyFolders)
{
    /// <summary>Файлы и папки, которые не удалось прочитать.</summary>
    public int UnreadableCount { get; init; }

    public TimeSpan Elapsed { get; init; }
}

/// <summary>Счётчики текущего поиска. Их можно читать из другого потока.</summary>
public sealed class DuplicateProgress
{
    private long _files;
    private long _compared;
    private long _toCompare;

    public long Files => Interlocked.Read(ref _files);

    public long ComparedBytes => Interlocked.Read(ref _compared);

    /// <summary>0, пока список файлов ещё составляется.</summary>
    public long BytesToCompare => Interlocked.Read(ref _toCompare);

    internal void AddFiles(int count) => Interlocked.Add(ref _files, count);

    internal void AddCompared(long bytes) => Interlocked.Add(ref _compared, bytes);

    internal void SetTotal(long bytes) => Interlocked.Exchange(ref _toCompare, bytes);
}

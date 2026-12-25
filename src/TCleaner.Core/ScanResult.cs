namespace TCleaner.Core;

public sealed record ScanResult(FolderNode Root, int UnreadableFolderCount, TimeSpan Elapsed);

/// <summary>Счётчики текущего сканирования. Их можно читать из другого потока.</summary>
public sealed class ScanProgress
{
    private long _files;
    private long _bytes;
    private volatile string _currentPath = "";

    public long Files => Interlocked.Read(ref _files);

    public long Bytes => Interlocked.Read(ref _bytes);

    public string CurrentPath => _currentPath;

    internal void Report(string path, int files, long bytes)
    {
        Interlocked.Add(ref _files, files);
        Interlocked.Add(ref _bytes, bytes);
        _currentPath = path;
    }
}

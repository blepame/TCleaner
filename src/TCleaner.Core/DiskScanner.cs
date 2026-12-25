using System.Collections.Concurrent;
using System.Diagnostics;

namespace TCleaner.Core;

/// <summary>
/// Считает размеры папок, обходя диск в несколько потоков. Только читает списки файлов:
/// сами файлы не открываются и ничего на диске не меняется.
/// </summary>
public static class DiskScanner
{
    /// <summary>Файлы от этого размера запоминаются поимённо, остальные входят в общую сумму.</summary>
    public const long LargeFileThreshold = 1024 * 1024;

    public static Task<ScanResult> ScanAsync(
        string path, ScanProgress? progress = null, CancellationToken cancellationToken = default)
    {
        var rootPath = Path.GetFullPath(path);
        if (!Directory.Exists(rootPath))
            throw new DirectoryNotFoundException(Strings.FolderNotFound(rootPath));

        // У корня диска косая черта обязательна ("C:\"), у обычной папки она лишняя.
        rootPath = Path.TrimEndingDirectorySeparator(rootPath);
        return Task.Run(() => Scan(rootPath, progress ?? new ScanProgress(), cancellationToken), cancellationToken);
    }

    private static ScanResult Scan(string rootPath, ScanProgress progress, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        var root = new FolderNode(rootPath, null);

        // Стек, а не очередь: обход вглубь держит в памяти меньше ожидающих папок.
        using var pending = new BlockingCollection<FolderNode>(new ConcurrentStack<FolderNode>());
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var remaining = 1;
        pending.Add(root, CancellationToken.None);

        var workers = new Task[Math.Clamp(Environment.ProcessorCount, 2, 16)];
        for (var i = 0; i < workers.Length; i++)
            workers[i] = Task.Factory.StartNew(Work, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

        try
        {
            Task.WaitAll(workers, CancellationToken.None);
        }
        catch (AggregateException e)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // Когда один поток падает, остальные завершаются отменой; интересна исходная ошибка.
            var cause = e.Flatten().InnerExceptions.FirstOrDefault(x => x is not OperationCanceledException);
            throw new IOException(Strings.ScanFailed(cause?.Message), cause);
        }

        cancellationToken.ThrowIfCancellationRequested();
        var unreadable = Summarize(root);
        return new ScanResult(root, unreadable, stopwatch.Elapsed);

        void Work()
        {
            try
            {
                using var reader = new DirectoryReader();
                foreach (var folder in pending.GetConsumingEnumerable(stop.Token))
                {
                    var fullPath = folder.FullPath;
                    ReadFolder(reader, folder, fullPath);
                    progress.Report(fullPath, folder.OwnFileCount, folder.OwnSize);

                    // Сначала учитываем подпапки, потом снимаем текущую: счётчик не обнулится раньше времени.
                    Interlocked.Add(ref remaining, folder.Folders.Count);
                    foreach (var child in folder.Folders)
                        pending.Add(child, stop.Token);

                    if (Interlocked.Decrement(ref remaining) == 0)
                        pending.CompleteAdding();
                }
            }
            catch
            {
                stop.Cancel();
                throw;
            }
        }
    }

    /// <summary>Складывает размеры снизу вверх и сортирует подпапки. Возвращает число непрочитанных папок.</summary>
    private static int Summarize(FolderNode root)
    {
        // Без рекурсии: вложенность папок ничем не ограничена, а стек потока ограничен.
        var order = new List<FolderNode> { root };
        for (var i = 0; i < order.Count; i++)
            order.AddRange(order[i].Folders);

        var unreadable = 0;
        for (var i = order.Count - 1; i >= 0; i--)
        {
            var node = order[i];
            node.TotalSize = node.OwnSize;
            node.TotalFileCount = node.OwnFileCount;
            node.TotalFolderCount = node.Folders.Count;
            foreach (var child in node.Folders)
            {
                node.TotalSize += child.TotalSize;
                node.TotalFileCount += child.TotalFileCount;
                node.TotalFolderCount += child.TotalFolderCount;
            }

            if (node.Folders.Count > 1)
                node.Folders = [.. node.Folders.OrderByDescending(f => f.TotalSize)];
            if (node.IsUnreadable)
                unreadable++;
        }

        return unreadable;
    }

    private static void ReadFolder(DirectoryReader reader, FolderNode folder, string fullPath)
    {
        var contents = new FolderContents(folder);
        folder.IsUnreadable = !reader.Read(fullPath, ref contents);
        folder.OwnSize = contents.Size;
        folder.OwnFileCount = contents.FileCount;
        if (contents.Folders is not null)
            folder.Folders = contents.Folders;
        if (contents.LargeFiles is not null)
        {
            contents.LargeFiles.Sort((a, b) => b.Size.CompareTo(a.Size));
            folder.LargeFiles = contents.LargeFiles;
        }
    }

    private struct FolderContents(FolderNode parent) : IEntryVisitor
    {
        public List<FolderNode>? Folders;
        public List<FileEntry>? LargeFiles;
        public long Size;
        public int FileCount;

        public void Visit(in NativeMethods.FullDirInfo info, ReadOnlySpan<char> name)
        {
            if ((info.FileAttributes & NativeMethods.AttributeDirectory) == 0)
            {
                FileCount++;
                Size += info.AllocationSize;
                if (info.AllocationSize >= LargeFileThreshold)
                    (LargeFiles ??= []).Add(new FileEntry(name.ToString(), info.AllocationSize));
            }
            else if (ShouldEnter(info))
            {
                (Folders ??= []).Add(new FolderNode(name.ToString(), parent));
            }
        }

        private static bool ShouldEnter(in NativeMethods.FullDirInfo info)
        {
            // Папка есть только в облаке: места не занимает, а её чтение вызвало бы загрузку из сети.
            if ((info.FileAttributes & NativeMethods.AttributeRecallOnOpen) != 0)
                return false;

            // По ссылкам не ходим: иначе одни и те же файлы посчитаются дважды или обход зациклится.
            return (info.FileAttributes & NativeMethods.AttributeReparsePoint) == 0
                   || (info.ReparseTag & NativeMethods.NameSurrogateBit) == 0;
        }
    }
}

using System.Diagnostics;

namespace TCleaner.Core.Junk;

public enum SkipReason
{
    /// <summary>Файлы открыты или запущены.</summary>
    InUse,

    /// <summary>Запущена программа, которой принадлежит кэш.</summary>
    AppRunning,

    /// <summary>Содержимое изменилось после того, как был показан список.</summary>
    Changed,

    NoAccess,

    /// <summary>Внутри оказалась ссылка на другое место.</summary>
    Unsafe,
}

public sealed record SkippedItem(JunkItem Item, SkipReason Reason);

public sealed record CleanReport(int DeletedFileCount, long FreedBytes, IReadOnlyList<SkippedItem> Skipped, bool WasCancelled);

/// <summary>Счётчики текущей очистки. Их можно читать из другого потока.</summary>
public sealed class CleanProgress
{
    private long _files;
    private long _bytes;

    public long Files => Interlocked.Read(ref _files);

    public long FreedBytes => Interlocked.Read(ref _bytes);

    internal void Report(long freedBytes)
    {
        Interlocked.Increment(ref _files);
        Interlocked.Add(ref _bytes, freedBytes);
    }
}

/// <summary>
/// Удаляет пункты, найденные <see cref="JunkScanner"/>. Перед удалением каждый пункт читается с диска
/// заново, и при любом расхождении со списком, который видел пользователь, остаётся нетронутым.
/// </summary>
public sealed class JunkCleaner(TimeProvider? time = null, Func<string, bool>? isProcessRunning = null)
{
    private readonly JunkScanner _scanner = new(time);
    private readonly Func<string, bool> _isProcessRunning = isProcessRunning ?? IsProcessRunning;

    /// <summary>Отмена останавливает очистку перед следующим файлом; уже удалённое попадает в отчёт.</summary>
    public Task<CleanReport> CleanAsync(
        IReadOnlyList<JunkItem> items, CleanProgress? progress = null, CancellationToken cancellationToken = default) =>
        Task.Run(() => Clean(items, progress ?? new CleanProgress(), cancellationToken), CancellationToken.None);

    public static bool IsProcessRunning(string name)
    {
        var processes = Process.GetProcessesByName(name);
        foreach (var process in processes)
            process.Dispose();
        return processes.Length > 0;
    }

    private CleanReport Clean(IReadOnlyList<JunkItem> items, CleanProgress progress, CancellationToken cancellationToken)
    {
        using var reader = new DirectoryReader();
        var skipped = new List<SkippedItem>();
        foreach (var item in items)
        {
            if (cancellationToken.IsCancellationRequested)
                break;
            if (CleanItem(item, reader, progress, cancellationToken) is { } reason)
                skipped.Add(new SkippedItem(item, reason));
        }

        return new CleanReport((int)progress.Files, progress.FreedBytes, skipped, cancellationToken.IsCancellationRequested);
    }

    private SkipReason? CleanItem(JunkItem item, DirectoryReader reader, CleanProgress progress, CancellationToken cancellationToken)
    {
        var location = item.Location;
        if (location.ProcessName is { } process && _isProcessRunning(process))
            return SkipReason.AppRunning;

        using var root = SafeDelete.OpenRoot(location.Root, out var rootFinalPath);
        if (root is null)
            return Directory.Exists(location.Root) ? SkipReason.Unsafe : null;

        var folders = item.Folders;
        if (folders.Count > 0)
        {
            if (!Directory.Exists(item.Path))
                return null; // уже удалили без нас

            var current = _scanner.ReadFolder(reader, location, item.Path);
            if (current.Item is null)
                return current.IsUnreadable ? SkipReason.NoAccess : SkipReason.Changed;

            // Пользователь соглашался удалить другой набор файлов. Кэш меняется постоянно,
            // поэтому там новые файлы просто остаются на месте.
            var known = item.Files.Select(f => f.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (location.Grouping == JunkGrouping.EachEntry && current.Item.Files.Any(f => !known.Contains(f.Path)))
                return SkipReason.Changed;
        }

        // Сначала проверяем всё и только потом удаляем, чтобы не оставить работающую программу без части файлов.
        var cutoff = _scanner.GetCutoff(location);
        foreach (var file in item.Files)
        {
            if (cancellationToken.IsCancellationRequested)
                return null;
            var status = SafeDelete.CheckFile(file.Path, ToFinalPath(file.Path), cutoff);
            if (status is not (DeleteStatus.Ok or DeleteStatus.Missing))
                return ToReason(status);
        }

        SkipReason? problem = null;
        foreach (var file in item.Files)
        {
            if (cancellationToken.IsCancellationRequested)
                return problem;
            var status = SafeDelete.DeleteFile(file.Path, ToFinalPath(file.Path), cutoff, out var freedBytes);
            if (status == DeleteStatus.Ok)
                progress.Report(freedBytes);
            else if (status != DeleteStatus.Missing)
                problem ??= ToReason(status);
        }

        // Папки кэша оставляем программе; во временных файлах убираем опустевшие, начиная с вложенных.
        if (location.Grouping == JunkGrouping.EachEntry)
        {
            for (var i = folders.Count - 1; i >= 0; i--)
                SafeDelete.DeleteEmptyFolder(folders[i], ToFinalPath(folders[i]));
        }

        return problem;

        // Где файл обязан оказаться на самом деле, если по дороге к нему нет ни одной ссылки.
        string ToFinalPath(string path) => rootFinalPath + path[location.Root.Length..];
    }

    private static SkipReason ToReason(DeleteStatus status) => status switch
    {
        DeleteStatus.InUse => SkipReason.InUse,
        DeleteStatus.Recent => SkipReason.Changed,
        DeleteStatus.Unsafe => SkipReason.Unsafe,
        _ => SkipReason.NoAccess,
    };
}

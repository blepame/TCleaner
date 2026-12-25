using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using TCleaner.Core.Junk;

namespace TCleaner.Core.Duplicates;

public enum KeepReason
{
    InUse,

    /// <summary>Файл изменился, переехал или исчез после проверки.</summary>
    Changed,

    /// <summary>Не осталось бы ни одной проверенной копии.</summary>
    LastCopy,

    NoAccess,
    TooLarge,
    NoRecycleBin,
    Protected,
}

public sealed record KeptItem(string Path, KeepReason Reason);

public sealed record RecycleReport(int RecycledCount, long RecycledBytes, IReadOnlyList<KeptItem> Kept, bool WasCancelled);

/// <summary>Какие копии из группы пользователь решил убрать.</summary>
public sealed record DuplicateSelection(DuplicateGroup Group, IReadOnlyList<DuplicateFile> ToRecycle);

/// <summary>
/// Отправляет выбранное в корзину. Пока убираются копии, остающийся файл открыт с запретом на
/// изменение и удаление, поэтому хотя бы одна проверенная копия сохраняется всегда.
/// </summary>
public sealed class DuplicateCleaner(IRecycler? recycler = null, ProtectedPaths? protectedPaths = null, TimeProvider? time = null)
{
    private readonly IRecycler _recycler = recycler ?? new ShellRecycler();
    private readonly ProtectedPaths _protected = protectedPaths ?? ProtectedPaths.Current;
    private readonly DuplicateScanner _scanner = new(protectedPaths, time);

    public Task<RecycleReport> CleanAsync(
        IReadOnlyList<DuplicateSelection> duplicates, IReadOnlyList<EmptyItem> empty,
        CleanProgress? progress = null, CancellationToken cancellationToken = default) =>
        Task.Run(() => StaThread.Run(() => Clean(duplicates, empty, progress ?? new CleanProgress(), cancellationToken)), CancellationToken.None);

    private RecycleReport Clean(
        IReadOnlyList<DuplicateSelection> duplicates, IReadOnlyList<EmptyItem> empty, CleanProgress progress, CancellationToken cancellationToken)
    {
        var kept = new List<KeptItem>();
        foreach (var selection in duplicates)
        {
            if (cancellationToken.IsCancellationRequested)
                break;
            CleanGroup(selection, kept, progress, cancellationToken);
        }

        using var reader = new DirectoryReader();
        foreach (var item in empty)
        {
            if (cancellationToken.IsCancellationRequested)
                break;
            var problem = item.IsFolder ? CheckEmptyFolder(reader, item.Path) : CheckFile(item.Path, null, 0);
            Recycle(item.Path, 0, problem, kept, progress);
        }

        return new RecycleReport((int)progress.Files, progress.FreedBytes, kept, cancellationToken.IsCancellationRequested);
    }

    private void CleanGroup(DuplicateSelection selection, List<KeptItem> kept, CleanProgress progress, CancellationToken cancellationToken)
    {
        var size = selection.Group.FileSize;
        using var original = selection.Group.Files.Except(selection.ToRecycle)
            .Select(f => HoldOriginal(f, size)).FirstOrDefault(h => h is not null);
        foreach (var file in selection.ToRecycle)
        {
            if (cancellationToken.IsCancellationRequested)
                return;
            Recycle(file.Path, size, original is null ? KeepReason.LastCopy : CheckFile(file.Path, file, size), kept, progress);
        }
    }

    private void Recycle(string path, long size, KeepReason? problem, List<KeptItem> kept, CleanProgress progress)
    {
        problem ??= _recycler.Recycle(path, size) switch
        {
            RecycleStatus.Ok => null,
            RecycleStatus.TooLarge => KeepReason.TooLarge,
            RecycleStatus.NoRecycleBin => KeepReason.NoRecycleBin,
            _ => KeepReason.NoAccess,
        };
        if (problem is { } reason)
            kept.Add(new KeptItem(path, reason));
        else
            progress.Report(size);
    }

    /// <summary>Открывает остающуюся копию так, чтобы её не могли изменить или удалить, пока открыт дескриптор.</summary>
    private static SafeFileHandle? HoldOriginal(DuplicateFile file, long size)
    {
        var handle = Open(file.Path, NativeMethods.FileReadData | NativeMethods.FileReadAttributes, NativeMethods.ShareRead);
        if (IsSame(handle, file.Path, file, size))
            return handle;
        handle.Dispose();
        return null;
    }

    /// <summary>Проверяет, что файл тот же, что и при поиске, и никем не занят. Без <paramref name="expected"/> — что он пуст.</summary>
    private KeepReason? CheckFile(string path, DuplicateFile? expected, long size)
    {
        if (_protected.Contains(path))
            return KeepReason.Protected;

        // Право на запись нужно лишь для проверки: Windows не даёт его для запущенных exe.
        // Файлам «только для чтения» оно недоступно всегда, поэтому для них обходимся без него.
        const uint access = NativeMethods.DeleteAccess | NativeMethods.FileReadAttributes;
        using var writable = Open(path, access | NativeMethods.FileWriteData, NativeMethods.ShareNone);
        var error = Marshal.GetLastPInvokeError();
        if (writable.IsInvalid && error is NativeMethods.ErrorSharingViolation or NativeMethods.ErrorLockViolation or NativeMethods.ErrorUserMappedFile)
            return KeepReason.InUse;

        using var readOnly = writable.IsInvalid ? Open(path, access, NativeMethods.ShareNone) : null;
        var handle = readOnly ?? writable;
        if (handle.IsInvalid)
        {
            return Marshal.GetLastPInvokeError() is NativeMethods.ErrorFileNotFound or NativeMethods.ErrorPathNotFound
                ? KeepReason.Changed
                : KeepReason.NoAccess;
        }

        return IsSame(handle, path, expected, size) ? null : KeepReason.Changed;
    }

    private KeepReason? CheckEmptyFolder(DirectoryReader reader, string path)
    {
        if (_protected.Contains(path))
            return KeepReason.Protected;
        using var root = SafeDelete.OpenRoot(path, out var finalPath);
        return root is not null && IsPath(finalPath, path) && _scanner.IsEmptyFolder(reader, path) ? null : KeepReason.Changed;
    }

    private static bool IsSame(SafeFileHandle handle, string path, DuplicateFile? expected, long size) =>
        FileState.Read(handle) is { IsLink: false } state
        && state.Length == size
        && (expected is null || (state.Id == expected.Id && state.Written == expected.Written))
        && IsPath(SafeDelete.GetFinalPath(handle), path);

    /// <summary>По дороге к файлу не появилось ни одной ссылки: настоящий путь совпадает с ожидаемым.</summary>
    private static bool IsPath(string? finalPath, string path) =>
        string.Equals(finalPath, NativeMethods.ToExtendedPath(path), StringComparison.OrdinalIgnoreCase);

    private static SafeFileHandle Open(string path, uint access, uint share) => NativeMethods.CreateFile(
        NativeMethods.ToExtendedPath(path), access, share, 0, NativeMethods.OpenExisting,
        NativeMethods.OpenReparsePoint | NativeMethods.OpenNoRecall, 0);
}

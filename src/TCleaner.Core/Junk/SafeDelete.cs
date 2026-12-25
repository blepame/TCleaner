using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace TCleaner.Core.Junk;

internal enum DeleteStatus
{
    Ok,
    Missing,
    InUse,
    NoAccess,
    Recent,

    /// <summary>Объект оказался не тем, что ожидалось: ссылкой или файлом из другого места.</summary>
    Unsafe,
}

/// <summary>
/// Удаляет по открытому дескриптору, а не по имени: проверяется и удаляется ровно один и тот же
/// объект, поэтому подменить файл или папку ссылкой между проверкой и удалением нельзя.
/// </summary>
internal static unsafe class SafeDelete
{
    private const uint BaseFlags = NativeMethods.OpenReparsePoint | NativeMethods.BackupSemantics;

    /// <summary>
    /// Открывает папку места и возвращает её настоящий путь. Пока дескриптор открыт, папку нельзя
    /// переименовать или подменить. Возвращает null, если это ссылка или открыть не удалось.
    /// </summary>
    public static SafeFileHandle? OpenRoot(string path, out string finalPath)
    {
        finalPath = "";
        var handle = NativeMethods.CreateFile(NativeMethods.ToExtendedPath(path), NativeMethods.FileListDirectory | NativeMethods.FileReadAttributes,
            NativeMethods.ShareReadWrite, 0, NativeMethods.OpenExisting, BaseFlags, 0);
        if (!handle.IsInvalid
            && GetBasicInfo(handle, out var info)
            && (info.FileAttributes & NativeMethods.AttributeReparsePoint) == 0
            && (info.FileAttributes & NativeMethods.AttributeDirectory) != 0
            && GetFinalPath(handle) is { } resolved)
        {
            finalPath = resolved;
            return handle;
        }

        handle.Dispose();
        return null;
    }

    /// <summary>Проверяет, что файл можно удалить, ничего с ним не делая.</summary>
    public static DeleteStatus CheckFile(string path, string expectedFinalPath, long cutoff)
    {
        using var handle = OpenFile(path, expectedFinalPath, cutoff, out var status);
        return status;
    }

    public static DeleteStatus DeleteFile(string path, string expectedFinalPath, long cutoff, out long freedBytes)
    {
        freedBytes = 0;
        using var handle = OpenFile(path, expectedFinalPath, cutoff, out var status);
        if (status != DeleteStatus.Ok)
            return status;

        NativeMethods.StandardInfo info;
        var hasSize = NativeMethods.GetFileInformationByHandleEx(
            handle, NativeMethods.FileStandardInfo, &info, (uint)sizeof(NativeMethods.StandardInfo));
        if (!MarkForDeletion(handle))
            return FromLastError();

        // Если у файла есть другие имена (жёсткие ссылки), данные остаются на диске.
        if (hasSize && info.NumberOfLinks <= 1)
            freedBytes = info.AllocationSize;
        return DeleteStatus.Ok;
    }

    /// <summary>Удаляет папку, только если она пуста: непустую Windows удалить таким способом не даст.</summary>
    public static void DeleteEmptyFolder(string path, string expectedFinalPath)
    {
        using var handle = NativeMethods.CreateFile(
            NativeMethods.ToExtendedPath(path), NativeMethods.DeleteAccess | NativeMethods.FileReadAttributes,
            NativeMethods.ShareAll, 0, NativeMethods.OpenExisting, BaseFlags, 0);
        if (!handle.IsInvalid && IsExpected(handle, expectedFinalPath, isFolder: true, out _))
            MarkForDeletion(handle);
    }

    private static SafeFileHandle OpenFile(string path, string expectedFinalPath, long cutoff, out DeleteStatus status)
    {
        // Общий доступ запрещён, поэтому файл не откроется, если с ним кто-то работает.
        // Право на запись нужно лишь для проверки: Windows не даёт его для запущенных exe и dll.
        var handle = NativeMethods.CreateFile(
            NativeMethods.ToExtendedPath(path),
            NativeMethods.DeleteAccess | NativeMethods.FileReadAttributes | NativeMethods.FileWriteData,
            NativeMethods.ShareNone, 0, NativeMethods.OpenExisting, BaseFlags, 0);
        if (handle.IsInvalid)
            status = FromLastError();
        else if (!IsExpected(handle, expectedFinalPath, isFolder: false, out var info))
            status = DeleteStatus.Unsafe;
        else if (JunkScanner.GetLatestTime(info.CreationTime, info.LastWriteTime, info.ChangeTime) > cutoff)
            status = DeleteStatus.Recent;
        else
            status = DeleteStatus.Ok;
        return handle;
    }

    private static bool IsExpected(SafeFileHandle handle, string expectedFinalPath, bool isFolder, out NativeMethods.BasicInfo info) =>
        GetBasicInfo(handle, out info)
        && (info.FileAttributes & NativeMethods.AttributeReparsePoint) == 0
        && (info.FileAttributes & NativeMethods.AttributeDirectory) != 0 == isFolder
        && string.Equals(GetFinalPath(handle), expectedFinalPath, StringComparison.OrdinalIgnoreCase);

    internal static bool GetBasicInfo(SafeFileHandle handle, out NativeMethods.BasicInfo info)
    {
        fixed (NativeMethods.BasicInfo* pointer = &info)
            return NativeMethods.GetFileInformationByHandleEx(handle, NativeMethods.FileBasicInfo, pointer, (uint)sizeof(NativeMethods.BasicInfo));
    }

    internal static string? GetFinalPath(SafeFileHandle handle)
    {
        const int maxLength = 32768;
        var buffer = new char[512];
        while (true)
        {
            uint length;
            fixed (char* pointer = buffer)
                length = NativeMethods.GetFinalPathNameByHandle(handle, pointer, (uint)buffer.Length, 0);
            if (length == 0 || length > maxLength)
                return null;
            if (length < buffer.Length)
                return new string(buffer, 0, (int)length);
            buffer = new char[length + 1];
        }
    }

    private static bool MarkForDeletion(SafeFileHandle handle)
    {
        var delete = 1;
        return NativeMethods.SetFileInformationByHandle(handle, NativeMethods.FileDispositionInfo, &delete, sizeof(int));
    }

    private static DeleteStatus FromLastError() => Marshal.GetLastPInvokeError() switch
    {
        NativeMethods.ErrorFileNotFound or NativeMethods.ErrorPathNotFound => DeleteStatus.Missing,
        NativeMethods.ErrorSharingViolation or NativeMethods.ErrorLockViolation or NativeMethods.ErrorUserMappedFile => DeleteStatus.InUse,
        _ => DeleteStatus.NoAccess,
    };
}

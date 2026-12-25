using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace TCleaner.Core;

internal static partial class NativeMethods
{
    public const uint FileListDirectory = 0x0001;
    public const uint FileReadData = 0x0001;
    public const uint FileWriteData = 0x0002;
    public const uint FileReadAttributes = 0x0080;
    public const uint DeleteAccess = 0x00010000;
    public const uint ShareNone = 0;
    public const uint ShareRead = 0x0001;
    public const uint ShareReadWrite = 0x0003;
    public const uint ShareAll = 0x0007; // read | write | delete: никому не мешаем работать с папкой
    public const uint OpenExisting = 3;
    public const uint BackupSemantics = 0x02000000; // без этого флага папку открыть нельзя

    public const uint OpenReparsePoint = 0x00200000; // открыть саму ссылку, а не то, на что она ведёт

    public const uint OpenNoRecall = 0x00100000; // не скачивать файл из облака
    public const uint SequentialScan = 0x08000000;

    public const int FileBasicInfo = 0;
    public const int FileStandardInfo = 1;
    public const int FileDispositionInfo = 4;
    public const int FileFullDirectoryInfo = 14;
    public const int FileIdInfo = 18;

    public const int ErrorFileNotFound = 2;
    public const int ErrorPathNotFound = 3;
    public const int ErrorNoMoreFiles = 18;
    public const int ErrorSharingViolation = 32;
    public const int ErrorLockViolation = 33;
    public const int ErrorUserMappedFile = 1224;

    public const uint AttributeReadOnly = 0x0001;
    public const uint AttributeHidden = 0x0002;
    public const uint AttributeSystem = 0x0004;
    public const uint AttributeDirectory = 0x0010;
    public const uint AttributeReparsePoint = 0x0400;
    public const uint AttributeOffline = 0x1000;
    public const uint AttributeRecallOnOpen = 0x00040000;
    public const uint AttributeRecallOnDataAccess = 0x00400000;

    /// <summary>Бит в теге reparse point: «это ссылка на другое место» (junction, symlink).</summary>
    public const uint NameSurrogateBit = 0x20000000;

    /// <summary>FILE_FULL_DIR_INFO; сразу за структурой в буфере лежит имя файла.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 72)]
    public struct FullDirInfo
    {
        public const int NameOffset = 68;

        [FieldOffset(0)] public uint NextEntryOffset;
        [FieldOffset(8)] public long CreationTime;
        [FieldOffset(24)] public long LastWriteTime;
        [FieldOffset(32)] public long ChangeTime;
        [FieldOffset(40)] public long EndOfFile;
        [FieldOffset(48)] public long AllocationSize;
        [FieldOffset(56)] public uint FileAttributes;
        [FieldOffset(60)] public uint FileNameLength; // в байтах
        [FieldOffset(64)] public uint ReparseTag; // EaSize; для reparse point здесь его тег
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct BasicInfo
    {
        public long CreationTime;
        public long LastAccessTime;
        public long LastWriteTime;
        public long ChangeTime;
        public uint FileAttributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct StandardInfo
    {
        public long AllocationSize;
        public long EndOfFile;
        public uint NumberOfLinks;
        public byte DeletePending;
        public byte Directory;
    }

    /// <summary>Уникальный номер файла. У разных имён одного файла (жёстких ссылок) он совпадает.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public record struct FileId
    {
        public ulong Volume;
        public ulong Low;
        public ulong High;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RecycleBinInfo
    {
        public int StructSize;
        public long Size;
        public long ItemCount;
    }

    /// <summary>Префикс \\?\ снимает ограничение в 260 символов на длину пути.</summary>
    public static string ToExtendedPath(string path)
    {
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal))
            return path;
        return path.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + path[2..] : @"\\?\" + path;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    public static partial SafeFileHandle CreateFile(
        string fileName, uint desiredAccess, uint shareMode, nint securityAttributes,
        uint creationDisposition, uint flagsAndAttributes, nint templateFile);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static unsafe partial bool GetFileInformationByHandleEx(
        SafeFileHandle file, int infoClass, void* buffer, uint bufferSize);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static unsafe partial bool SetFileInformationByHandle(
        SafeFileHandle file, int infoClass, void* buffer, uint bufferSize);

    [LibraryImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", SetLastError = true)]
    public static unsafe partial uint GetFinalPathNameByHandle(
        SafeFileHandle file, char* path, uint pathLength, uint flags);

    [LibraryImport("kernel32.dll", EntryPoint = "GetVolumeNameForVolumeMountPointW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static unsafe partial bool GetVolumeName(string mountPoint, char* volumeName, uint length);

    [LibraryImport("shell32.dll", EntryPoint = "SHQueryRecycleBinW", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int QueryRecycleBin(string? rootPath, ref RecycleBinInfo info);

    [LibraryImport("shell32.dll", EntryPoint = "SHEmptyRecycleBinW", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int EmptyRecycleBin(nint window, string? rootPath, uint flags);
}

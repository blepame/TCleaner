using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace TCleaner.Core.Duplicates;

public enum RecycleStatus
{
    Ok,

    /// <summary>Не помещается в корзину: Windows удалила бы файл насовсем или вытеснила бы из корзины старые.</summary>
    TooLarge,

    /// <summary>На этом диске корзины нет или она отключена.</summary>
    NoRecycleBin,

    Failed,
}

public interface IRecycler
{
    RecycleStatus Recycle(string path, long size);
}

/// <summary>
/// Переносит в корзину средствами Windows. Если перенести нельзя, оставляет файл на месте:
/// безвозвратного удаления здесь не бывает. Вызывать нужно из потока STA.
/// </summary>
public sealed class ShellRecycler : IRecycler
{
    internal const uint Silent = 0x4, NoConfirmation = 0x10, AllowUndo = 0x40, NoErrorUi = 0x400;

    // Без этого флага вместе с page.html Windows удалила бы и папку page_files.
    private const uint NoConnectedElements = 0x2000;
    private const uint RecycleOnDelete = 0x80000;

    private readonly uint _flags;

    public ShellRecycler()
        : this(Silent | NoConfirmation | AllowUndo | NoErrorUi | NoConnectedElements | RecycleOnDelete)
    {
    }

    /// <summary>Для теста, в котором Windows просят удалить файл насовсем.</summary>
    internal ShellRecycler(uint flags)
    {
        _flags = flags;
    }

    /// <summary>Путь последнего файла внутри корзины.</summary>
    internal string? LastRecycledPath { get; private set; }

    public RecycleStatus Recycle(string path, long size)
    {
        LastRecycledPath = null;
        // Оболочка Windows отбрасывает точки и пробелы в конце имени и приняла бы «a.txt » за «a.txt».
        if (Path.GetFullPath(path) != path)
            return RecycleStatus.Failed;
        if (CheckSpace(path, size) is not RecycleStatus.Ok and var problem)
            return problem;

        var operation = (IFileOperation)new FileOperation();
        var sink = new Sink();
        try
        {
            if (SHCreateItemFromParsingName(path, 0, typeof(IShellItem).GUID, out var item) != 0)
                return RecycleStatus.Failed;
            operation.SetOperationFlags(_flags);
            operation.DeleteItem(item, sink);
            var result = operation.PerformOperations();
            operation.GetAnyOperationsAborted(out var aborted);
            LastRecycledPath = sink.RecycledPath;
            if (sink.WasRefused)
                return RecycleStatus.NoRecycleBin;
            return result == 0 && !aborted && sink.Succeeded ? RecycleStatus.Ok : RecycleStatus.Failed;
        }
        catch (COMException)
        {
            return sink.WasRefused ? RecycleStatus.NoRecycleBin : RecycleStatus.Failed;
        }
        finally
        {
            Marshal.FinalReleaseComObject(operation);
        }
    }

    private static RecycleStatus CheckSpace(string path, long size)
    {
        const string settings = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket";
        const string policies = @"\Software\Microsoft\Windows\CurrentVersion\Policies\Explorer";
        if (new[] { "HKEY_CURRENT_USER", "HKEY_LOCAL_MACHINE" }.Any(hive => Registry.GetValue(hive + policies, "NoRecycleFiles", 0) is int and not 0))
            return RecycleStatus.NoRecycleBin;

        var root = Path.GetPathRoot(path)!;
        if (GetVolumeId(root) is not { } volume)
            return RecycleStatus.NoRecycleBin;
        var volumeSettings = $@"{settings}\Volume\{volume}";
        if (Registry.GetValue(volumeSettings, "NukeOnDelete", 0) is int and not 0)
            return RecycleStatus.NoRecycleBin;
        if (size == 0)
            return RecycleStatus.Ok;

        // Если предел неизвестен, решение остаётся за проверкой в Sink.PreDeleteItem.
        if (Registry.GetValue(volumeSettings, "MaxCapacity", null) is not int megabytes)
            return RecycleStatus.Ok;
        var info = new NativeMethods.RecycleBinInfo { StructSize = Marshal.SizeOf<NativeMethods.RecycleBinInfo>() };
        if (NativeMethods.QueryRecycleBin(root, ref info) != 0)
            return RecycleStatus.NoRecycleBin;
        return Fits(size, info.Size, (uint)megabytes) ? RecycleStatus.Ok : RecycleStatus.TooLarge;
    }

    internal static bool Fits(long size, long used, long capacityMegabytes) => size <= capacityMegabytes * 1024 * 1024 - used;

    private static unsafe string? GetVolumeId(string root)
    {
        // Ответ имеет вид \\?\Volume{...}\
        const int length = 64;
        var buffer = stackalloc char[length];
        if (!NativeMethods.GetVolumeName(root, buffer, length))
            return null;
        var name = new string(buffer);
        var start = name.IndexOf('{');
        var end = name.IndexOf('}');
        return start >= 0 && end > start ? name[start..(end + 1)] : null;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(string path, nint context, in Guid id, [MarshalAs(UnmanagedType.Interface)] out IShellItem item);

    private sealed class Sink : IFileOperationProgressSink
    {
        private const uint RecycleIfPossible = 0x80;
        private const int Abort = unchecked((int)0x80004004);

        public bool WasRefused { get; private set; }

        public bool Succeeded { get; private set; }

        public string? RecycledPath { get; private set; }

        public int PreDeleteItem(uint flags, IShellItem item)
        {
            // Флага нет, когда Windows собирается удалить файл насовсем. Останавливаем её.
            if ((flags & RecycleIfPossible) != 0)
                return 0;
            WasRefused = true;
            return Abort;
        }

        public int PostDeleteItem(uint flags, IShellItem item, int result, IShellItem? recycled)
        {
            Succeeded = result >= 0 && recycled is not null;
            if (recycled is not null && recycled.GetDisplayName(0x80058000, out var path) == 0)
                RecycledPath = path;
            return 0;
        }

        public int StartOperations() => 0;
        public int FinishOperations(int result) => 0;
        public int PreRenameItem(uint flags, nint item, nint name) => 0;
        public int PostRenameItem(uint flags, nint item, nint name, int result, nint created) => 0;
        public int PreMoveItem(uint flags, nint item, nint destination, nint name) => 0;
        public int PostMoveItem(uint flags, nint item, nint destination, nint name, int result, nint created) => 0;
        public int PreCopyItem(uint flags, nint item, nint destination, nint name) => 0;
        public int PostCopyItem(uint flags, nint item, nint destination, nint name, int result, nint created) => 0;
        public int PreNewItem(uint flags, nint destination, nint name) => 0;
        public int PostNewItem(uint flags, nint destination, nint name, nint template, uint attributes, int result, nint created) => 0;
        public int UpdateProgress(uint total, uint done) => 0;
        public int ResetTimer() => 0;
        public int PauseTimer() => 0;
        public int ResumeTimer() => 0;
    }

    [ComImport, Guid("3ad05575-8857-4850-9277-11b85bdb8e09")]
    private class FileOperation;

    // Порядок методов в интерфейсах ниже задан Windows, менять его нельзя.
    [ComImport, Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOperation
    {
        uint Advise(nint sink);
        void Unadvise(uint cookie);
        void SetOperationFlags(uint flags);
        void SetProgressMessage(nint message);
        void SetProgressDialog(nint dialog);
        void SetProperties(nint properties);
        void SetOwnerWindow(nint window);
        void ApplyPropertiesToItem(nint item);
        void ApplyPropertiesToItems(nint items);
        void RenameItem(nint item, nint name, nint sink);
        void RenameItems(nint items, nint name);
        void MoveItem(nint item, nint destination, nint name, nint sink);
        void MoveItems(nint items, nint destination);
        void CopyItem(nint item, nint destination, nint name, nint sink);
        void CopyItems(nint items, nint destination);
        void DeleteItem(IShellItem item, IFileOperationProgressSink sink);
        void DeleteItems(nint items);
        void NewItem(nint destination, uint attributes, nint name, nint template, nint sink);
        [PreserveSig] int PerformOperations();
        void GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool aborted);
    }

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        void BindToHandler(nint context, in Guid handler, in Guid id, out nint result);
        void GetParent(out nint parent);
        [PreserveSig] int GetDisplayName(uint kind, [MarshalAs(UnmanagedType.LPWStr)] out string name);
        void GetAttributes(uint mask, out uint attributes);
        void Compare(nint item, uint hint, out int order);
    }

    [ComImport, Guid("04b0f1a7-9490-44bc-96e1-4296a31252e2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOperationProgressSink
    {
        [PreserveSig] int StartOperations();
        [PreserveSig] int FinishOperations(int result);
        [PreserveSig] int PreRenameItem(uint flags, nint item, nint name);
        [PreserveSig] int PostRenameItem(uint flags, nint item, nint name, int result, nint created);
        [PreserveSig] int PreMoveItem(uint flags, nint item, nint destination, nint name);
        [PreserveSig] int PostMoveItem(uint flags, nint item, nint destination, nint name, int result, nint created);
        [PreserveSig] int PreCopyItem(uint flags, nint item, nint destination, nint name);
        [PreserveSig] int PostCopyItem(uint flags, nint item, nint destination, nint name, int result, nint created);
        [PreserveSig] int PreDeleteItem(uint flags, IShellItem item);
        [PreserveSig] int PostDeleteItem(uint flags, IShellItem item, int result, IShellItem? recycled);
        [PreserveSig] int PreNewItem(uint flags, nint destination, nint name);
        [PreserveSig] int PostNewItem(uint flags, nint destination, nint name, nint template, uint attributes, int result, nint created);
        [PreserveSig] int UpdateProgress(uint total, uint done);
        [PreserveSig] int ResetTimer();
        [PreserveSig] int PauseTimer();
        [PreserveSig] int ResumeTimer();
    }
}

using System.Runtime.InteropServices;

namespace TCleaner.Core.Junk;

public readonly record struct RecycleBinState(long Size, long ItemCount);

public interface IRecycleBin
{
    RecycleBinState Query();

    /// <summary>Безвозвратно очищает корзину на всех дисках. Возвращает false при ошибке.</summary>
    bool Empty();
}

/// <summary>Корзина текущего пользователя. Работает через штатные функции Windows, а не через файлы.</summary>
public sealed class ShellRecycleBin : IRecycleBin
{
    private const uint NoConfirmation = 1, NoProgress = 2, NoSound = 4;

    public RecycleBinState Query()
    {
        var info = new NativeMethods.RecycleBinInfo { StructSize = Marshal.SizeOf<NativeMethods.RecycleBinInfo>() };
        return NativeMethods.QueryRecycleBin(null, ref info) == 0 ? new RecycleBinState(info.Size, info.ItemCount) : default;
    }

    // Подтверждение показывает сама программа до вызова этого метода.
    public bool Empty() =>
        StaThread.Run(() => NativeMethods.EmptyRecycleBin(0, null, NoConfirmation | NoProgress | NoSound) == 0);
}

public static class RecycleBinCleaner
{
    /// <summary>Очищает корзину, если в ней ровно то, что видел пользователь.</summary>
    public static (long FreedBytes, SkipReason? Problem) Empty(IRecycleBin bin, RecycleBinState expected)
    {
        var before = bin.Query();
        if (before.ItemCount == 0)
            return (0, null);
        if (before != expected)
            return (0, SkipReason.Changed);

        SkipReason? problem = bin.Empty() ? null : SkipReason.NoAccess;
        return (Math.Max(0, before.Size - bin.Query().Size), problem);
    }
}

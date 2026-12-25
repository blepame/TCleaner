using System.Runtime.InteropServices;

namespace TCleaner.Core;

/// <summary>Получает по одной записи из списка файлов папки.</summary>
internal interface IEntryVisitor
{
    void Visit(in NativeMethods.FullDirInfo info, ReadOnlySpan<char> name);
}

/// <summary>
/// Читает список файлов папки крупными порциями, не открывая сами файлы.
/// Экземпляр держит один буфер, поэтому у каждого потока должен быть свой.
/// </summary>
internal sealed unsafe class DirectoryReader : IDisposable
{
    private const int BufferSize = 64 * 1024;

    private readonly byte* _buffer = (byte*)NativeMemory.AlignedAlloc(BufferSize, 8);

    public void Dispose() => NativeMemory.AlignedFree(_buffer);

    /// <returns>false, если папку не удалось прочитать целиком.</returns>
    public bool Read<TVisitor>(string path, ref TVisitor visitor) where TVisitor : struct, IEntryVisitor
    {
        using var handle = NativeMethods.CreateFile(
            NativeMethods.ToExtendedPath(path), NativeMethods.FileListDirectory, NativeMethods.ShareAll, 0,
            NativeMethods.OpenExisting, NativeMethods.BackupSemantics, 0);
        if (handle.IsInvalid)
            return false;

        while (NativeMethods.GetFileInformationByHandleEx(
                   handle, NativeMethods.FileFullDirectoryInfo, _buffer, BufferSize))
        {
            var entry = _buffer;
            while (true)
            {
                var info = (NativeMethods.FullDirInfo*)entry;
                var name = new ReadOnlySpan<char>(
                    entry + NativeMethods.FullDirInfo.NameOffset, (int)info->FileNameLength / sizeof(char));
                if (name is not ("." or ".."))
                    visitor.Visit(in *info, name);

                if (info->NextEntryOffset == 0)
                    break;
                entry += info->NextEntryOffset;
            }
        }

        // «Файл не найден» — нормальный ответ для совсем пустого корня диска.
        return Marshal.GetLastPInvokeError() is NativeMethods.ErrorNoMoreFiles or NativeMethods.ErrorFileNotFound;
    }
}

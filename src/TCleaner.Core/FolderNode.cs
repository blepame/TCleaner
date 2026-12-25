namespace TCleaner.Core;

/// <summary>Файл, достаточно большой, чтобы показывать его отдельной строкой.</summary>
public readonly record struct FileEntry(string Name, long Size);

/// <summary>
/// Папка в дереве результатов. Во всех размерах учитывается место, реально занятое на диске,
/// а не «логическая» длина файла: у сжатых и облачных файлов это разные величины.
/// </summary>
public sealed class FolderNode
{
    internal FolderNode(string name, FolderNode? parent)
    {
        Name = name;
        Parent = parent;
    }

    /// <summary>Имя папки; у корня сканирования — полный путь.</summary>
    public string Name { get; }

    public FolderNode? Parent { get; }

    /// <summary>Подпапки, от больших к меньшим.</summary>
    public IReadOnlyList<FolderNode> Folders { get; internal set; } = [];

    /// <summary>Крупные файлы непосредственно в этой папке, от больших к меньшим.</summary>
    public IReadOnlyList<FileEntry> LargeFiles { get; internal set; } = [];

    /// <summary>Размер файлов непосредственно в этой папке.</summary>
    public long OwnSize { get; internal set; }

    public int OwnFileCount { get; internal set; }

    /// <summary>Размер вместе со всеми вложенными папками.</summary>
    public long TotalSize { get; internal set; }

    public long TotalFileCount { get; internal set; }

    public long TotalFolderCount { get; internal set; }

    /// <summary>Папку не удалось прочитать целиком, поэтому её размер занижен.</summary>
    public bool IsUnreadable { get; internal set; }

    public string FullPath
    {
        get
        {
            if (Parent is null)
                return Name;

            var parts = new Stack<string>();
            var node = this;
            for (; node.Parent is not null; node = node.Parent)
                parts.Push(node.Name);

            var root = node.Name;
            return (root.EndsWith('\\') ? root : root + "\\") + string.Join('\\', parts);
        }
    }
}

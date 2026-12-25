using System.IO;
using System.Runtime.InteropServices;

namespace TCleaner.App.ViewModels;

/// <summary>Личные папки пользователя, даже если он перенёс их на другой диск.</summary>
internal static class PersonalFolders
{
    private static readonly Guid Downloads = new("374DE290-123F-4565-9164-39C4925E467B");

    public static IEnumerable<string> Get()
    {
        var folders = new List<string>();
        if (SHGetKnownFolderPath(Downloads, 0, 0, out var downloads) == 0)
            folders.Add(downloads);
        folders.AddRange(new[]
        {
            Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.MyPictures,
            Environment.SpecialFolder.MyVideos, Environment.SpecialFolder.MyMusic,
        }.Select(Environment.GetFolderPath));
        return folders.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase);
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath(in Guid id, uint flags, nint token, [MarshalAs(UnmanagedType.LPWStr)] out string path);
}

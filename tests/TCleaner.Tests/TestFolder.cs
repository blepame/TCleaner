using System.Diagnostics;

namespace TCleaner.Tests;

/// <summary>
/// Временная папка теста. «Сегодня» для программы наступает через десять дней, поэтому только что
/// созданные файлы считаются старыми.
/// </summary>
internal sealed class TestFolder : TimeProvider, IDisposable
{
    public static readonly DateTimeOffset Now = DateTimeOffset.UtcNow.AddDays(10);

    public string Root { get; } = Directory.CreateTempSubdirectory("TCleanerTests-").FullName;

    public override DateTimeOffset GetUtcNow() => Now;

    public string PathOf(string relativePath) => Path.Combine(Root, relativePath);

    public string CreateFile(string relativePath, byte[] content)
    {
        var path = PathOf(relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, content);
        return path;
    }

    public string CreateFolder(string relativePath) => Directory.CreateDirectory(PathOf(relativePath)).FullName;

    public static void MakeLink(string kind, string link, string target)
    {
        using var process = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink {kind} \"{link}\" \"{target}\"") { CreateNoWindow = true, RedirectStandardOutput = true })!;
        process.WaitForExit();
        Assert.True(Path.Exists(link));
    }

    public void Dispose() => Delete(Root);

    /// <summary>Удаляет папку, не заходя в ссылки: снимаются только они сами.</summary>
    public static void Delete(string folder)
    {
        foreach (var entry in new DirectoryInfo(folder).GetFileSystemInfos())
        {
            if (entry is DirectoryInfo && entry.LinkTarget is null)
            {
                Delete(entry.FullName);
                continue;
            }

            if (entry is FileInfo)
                entry.Attributes = FileAttributes.Normal;
            DeletePatiently(entry);
        }

        Directory.Delete(folder);
    }

    /// <summary>Файл только что остановленной программы Windows отпускает не сразу.</summary>
    private static void DeletePatiently(FileSystemInfo entry)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                entry.Delete();
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && attempt < 40)
            {
                Thread.Sleep(50);
            }
        }
    }
}

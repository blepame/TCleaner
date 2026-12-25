using System.Diagnostics;
using System.Security.Cryptography;
using TCleaner.Core;

namespace TCleaner.Tests;

/// <summary>Каждый тест работает только в собственной временной папке.</summary>
public sealed class DiskScannerTests : IDisposable
{
    private const int Mb = 1024 * 1024;

    private readonly string _root = Directory.CreateTempSubdirectory("TCleanerTests-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task Sums_sizes_through_all_levels()
    {
        CreateFile(@"a\one.bin", 2 * Mb);
        CreateFile(@"a\deep\two.bin", 3 * Mb);
        CreateFile(@"b\three.bin", Mb);

        var result = await DiskScanner.ScanAsync(_root);

        Assert.Equal(6 * Mb, result.Root.TotalSize);
        Assert.Equal(3, result.Root.TotalFileCount);
        Assert.Equal(3, result.Root.TotalFolderCount);
        Assert.Equal(0, result.UnreadableFolderCount);
        var a = result.Root.Folders.Single(f => f.Name == "a");
        Assert.Equal(5 * Mb, a.TotalSize);
        Assert.Equal(2 * Mb, a.OwnSize);
        Assert.Equal(Path.Combine(_root, "a", "deep"), a.Folders.Single().FullPath);
    }

    [Fact]
    public async Task Sorts_folders_and_files_from_largest()
    {
        CreateFile(@"small\f.bin", Mb);
        CreateFile(@"large\f.bin", 4 * Mb);
        CreateFile(@"medium\f.bin", 2 * Mb);
        CreateFile("x.bin", Mb);
        CreateFile("y.bin", 3 * Mb);

        var root = (await DiskScanner.ScanAsync(_root)).Root;

        Assert.Equal(["large", "medium", "small"], root.Folders.Select(f => f.Name));
        Assert.Equal(["y.bin", "x.bin"], root.LargeFiles.Select(f => f.Name));
    }

    [Fact]
    public async Task Small_files_are_counted_but_not_listed()
    {
        CreateFile("small.bin", 64 * 1024);

        var root = (await DiskScanner.ScanAsync(_root)).Root;

        Assert.Empty(root.LargeFiles);
        Assert.Equal(1, root.OwnFileCount);
        Assert.Equal(64 * 1024, root.OwnSize);
    }

    [Fact]
    public async Task Empty_folder_is_readable()
    {
        var result = await DiskScanner.ScanAsync(_root + "\\");

        Assert.Equal(0, result.Root.TotalSize);
        Assert.Equal(0, result.UnreadableFolderCount);
        Assert.Equal(_root, result.Root.FullPath);
    }

    [Fact]
    public async Task Does_not_follow_junctions()
    {
        CreateFile(@"data\f.bin", 2 * Mb);
        // Ссылка на саму корневую папку: при переходе по ней обход зациклился бы.
        var junction = Path.Combine(_root, "loop");
        using (var process = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{junction}\" \"{_root}\"")
               { CreateNoWindow = true, RedirectStandardOutput = true })!)
            await process.WaitForExitAsync();
        Assert.True(Directory.Exists(junction));

        try
        {
            var root = (await DiskScanner.ScanAsync(_root)).Root;

            Assert.Equal(2 * Mb, root.TotalSize);
            Assert.Equal(["data"], root.Folders.Select(f => f.Name));
        }
        finally
        {
            Directory.Delete(junction); // удаляет только саму ссылку
        }
    }

    [Fact]
    public async Task Handles_paths_longer_than_260_characters()
    {
        var folder = string.Join('\\', Enumerable.Repeat(new string('d', 60), 6));
        CreateFile(folder + @"\f.bin", Mb);

        var root = (await DiskScanner.ScanAsync(_root)).Root;

        Assert.Equal(Mb, root.TotalSize);
        Assert.Equal(6, root.TotalFolderCount);
    }

    [Fact]
    public async Task Reads_folders_larger_than_one_buffer()
    {
        for (var i = 0; i < 2000; i++)
            CreateFile($"file-with-a-reasonably-long-name-{i:0000}.txt", 0);

        var root = (await DiskScanner.ScanAsync(_root)).Root;

        Assert.Equal(2000, root.TotalFileCount);
    }

    [Fact]
    public async Task Leaves_files_untouched()
    {
        CreateFile(@"a\f.bin", Mb);
        var before = Snapshot();

        await DiskScanner.ScanAsync(_root);

        Assert.Equal(before, Snapshot());

        // Время берём у самого файла или папки, а не из списка родителя: NTFS обновляет запись
        // в списке с задержкой, и она может измениться от простого просмотра папки.
        string[] Snapshot() => [.. Directory
            .EnumerateFileSystemEntries(_root, "*", SearchOption.AllDirectories)
            .Select(p => $"{p}|{File.GetLastWriteTimeUtc(p).Ticks}|{File.GetAttributes(p)}|{Hash(p)}")
            .Order()];

        static string Hash(string path) =>
            File.Exists(path) ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))) : "";
    }

    [Fact]
    public async Task Reports_progress_matching_the_result()
    {
        CreateFile(@"a\f.bin", 2 * Mb);
        CreateFile(@"b\g.bin", Mb);
        var progress = new ScanProgress();

        var root = (await DiskScanner.ScanAsync(_root, progress)).Root;

        Assert.Equal(root.TotalSize, progress.Bytes);
        Assert.Equal(root.TotalFileCount, progress.Files);
    }

    [Fact]
    public async Task Can_be_cancelled_while_running()
    {
        using var cancellation = new CancellationTokenSource();
        var scan = DiskScanner.ScanAsync(Environment.GetFolderPath(Environment.SpecialFolder.Windows), null, cancellation.Token);
        cancellation.CancelAfter(50);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scan);
    }

    [Fact]
    public async Task Missing_folder_is_an_error() =>
        await Assert.ThrowsAsync<DirectoryNotFoundException>(() => DiskScanner.ScanAsync(Path.Combine(_root, "нет")));

    private void CreateFile(string relativePath, int size)
    {
        var path = Path.Combine(_root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[size]);
    }
}

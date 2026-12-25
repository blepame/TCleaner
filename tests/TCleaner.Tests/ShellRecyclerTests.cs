using TCleaner.Core;
using TCleaner.Core.Duplicates;

namespace TCleaner.Tests;

/// <summary>Работает с настоящей корзиной, но кладёт туда и убирает оттуда только собственные файлы.</summary>
public sealed class ShellRecyclerTests : IDisposable
{
    private readonly TestFolder _folder = new();
    private readonly List<string> _recycled = [];

    public void Dispose()
    {
        foreach (var path in _recycled)
        {
            // Корзина хранит данные в $R…, а сведения о них — в $I… с тем же окончанием.
            var info = Path.Combine(Path.GetDirectoryName(path)!, "$I" + Path.GetFileName(path)[2..]);
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
            else
                File.Delete(path);
            File.Delete(info);
        }

        _folder.Dispose();
    }

    [Fact]
    public void Moves_a_file_to_the_bin_intact()
    {
        var file = _folder.CreateFile("файл с пробелами.txt", [1, 2, 3]);

        var recycled = Recycle(file);

        Assert.False(File.Exists(file));
        Assert.Contains("$Recycle.Bin", recycled, StringComparison.OrdinalIgnoreCase);
        Assert.Equal([1, 2, 3], File.ReadAllBytes(recycled));
    }

    [Fact]
    public void Moves_read_only_files_and_folders()
    {
        var file = _folder.CreateFile("a.txt", [1]);
        File.SetAttributes(file, FileAttributes.ReadOnly);
        var folder = _folder.CreateFolder(@"outer\inner");

        File.SetAttributes(Recycle(file), FileAttributes.Normal);
        Recycle(Path.GetDirectoryName(folder)!);

        Assert.False(File.Exists(file));
        Assert.False(Directory.Exists(folder));
    }

    [Fact]
    public void Web_page_does_not_take_its_folder_along()
    {
        var page = _folder.CreateFile("page.html", [1]);
        var picture = _folder.CreateFile(@"page_files\picture.png", [1]);

        Recycle(page);

        Assert.True(File.Exists(picture));
    }

    [Fact]
    public void Refuses_when_windows_would_delete_for_good()
    {
        var file = _folder.CreateFile("a.txt", [1]);
        var recycler = new ShellRecycler(ShellRecycler.Silent | ShellRecycler.NoConfirmation | ShellRecycler.NoErrorUi);

        Assert.Equal(RecycleStatus.NoRecycleBin, StaThread.Run(() => recycler.Recycle(file, 1)));
        Assert.True(File.Exists(file));
    }

    [Fact]
    public void Refuses_a_name_the_shell_would_misread()
    {
        var other = _folder.CreateFile("a.txt", [1]);

        Assert.Equal(RecycleStatus.Failed, StaThread.Run(() => new ShellRecycler().Recycle(other + " ", 1)));
        Assert.True(File.Exists(other));
    }

    [Fact]
    public void Refuses_a_file_larger_than_the_bin()
    {
        var file = _folder.CreateFile("a.txt", [1]);

        // Размер сообщаем заведомо невозможный; сам файл крошечный.
        Assert.Equal(RecycleStatus.TooLarge, StaThread.Run(() => new ShellRecycler().Recycle(file, long.MaxValue / 2)));
        Assert.True(File.Exists(file));
    }

    [Theory]
    [InlineData(1024 * 1024, 0, 1, true)]
    [InlineData(1024 * 1024, 1, 1, false)] // поместился бы, только вытеснив старый файл
    public void Counts_what_is_already_in_the_bin(long size, long used, long capacity, bool fits) =>
        Assert.Equal(fits, ShellRecycler.Fits(size, used, capacity));

    private string Recycle(string path)
    {
        var recycler = new ShellRecycler();
        var status = StaThread.Run(() => recycler.Recycle(path, 1));
        if (recycler.LastRecycledPath is { } recycled)
            _recycled.Add(recycled);
        Assert.Equal(RecycleStatus.Ok, status);
        return recycler.LastRecycledPath!;
    }
}

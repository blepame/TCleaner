using TCleaner.Core.Duplicates;

namespace TCleaner.Tests;

public sealed class DuplicateTests : IDisposable
{
    private readonly TestFolder _folder = new();
    private readonly FakeRecycler _recycler;

    public DuplicateTests()
    {
        _recycler = new FakeRecycler();
    }

    private ProtectedPaths Protected => new([_folder.PathOf("Windows")]);

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task Finds_files_with_the_same_content_whatever_their_names()
    {
        Create("a.jpg", 1);
        Create(@"sub\completely different.png", 1);
        Create("a (1).jpg", 2); // похожее имя и тот же размер, но другое содержимое

        var group = Assert.Single((await Scan()).Groups);

        Assert.Equal(["a.jpg", @"sub\completely different.png"], Names(group).Order());
        Assert.Equal(5000, group.WastedSize);
    }

    [Fact]
    public async Task Difference_in_the_last_byte_of_a_large_file_matters()
    {
        var content = new byte[3_000_000];
        _folder.CreateFile("one.bin", content);
        _folder.CreateFile("two.bin", content);
        content[^1] = 1;
        _folder.CreateFile("three.bin", content);

        Assert.Equal(["one.bin", "two.bin"], Names(Assert.Single((await Scan()).Groups)).Order());
    }

    [Fact]
    public async Task Oldest_copy_comes_first()
    {
        Create("a.bin", 1);
        var oldest = Create("z.bin", 1);
        File.SetCreationTimeUtc(oldest, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        Assert.Equal(oldest, Assert.Single((await Scan()).Groups).Files[0].Path);
    }

    [Fact]
    public async Task Hard_links_are_not_copies()
    {
        TestFolder.MakeLink("/H", _folder.PathOf("link.bin"), Create("a.bin", 1));

        Assert.Empty((await Scan()).Groups);
    }

    [Fact]
    public async Task Skips_places_where_copies_are_needed()
    {
        Create("mine.bin", 1);
        Create(@"Windows\System32\x.bin", 1);
        Create(@"steamapps\common\x.bin", 1);
        Create(@".cache\x.bin", 1);
        Create(@"project\src\x.bin", 1);
        _folder.CreateFolder(@"project\.git");
        Create(@"game\data\x.bin", 1);
        Create(@"game\game.exe", 2);
        Create(@"game\engine.dll", 3);
        File.SetAttributes(Create("hidden.bin", 1), FileAttributes.Hidden);
        TestFolder.MakeLink("/J", _folder.PathOf("loop"), _folder.Root);

        var result = await Scan();

        Assert.Empty(result.Groups);
        Assert.Empty(result.EmptyFolders);
    }

    [Fact]
    public async Task Overlapping_folders_do_not_double_the_files()
    {
        Create(@"sub\a.bin", 1);

        Assert.Empty((await Scan(_folder.Root, _folder.PathOf("sub"), _folder.Root + "\\")).Groups);
    }

    [Fact]
    public void Protected_folder_cannot_be_chosen_even_through_a_link()
    {
        var inside = _folder.CreateFolder(@"Windows\System32");
        TestFolder.MakeLink("/J", _folder.PathOf("link"), inside);
        var similar = _folder.CreateFolder("Windows backup");
        var scanner = new DuplicateScanner(Protected, _folder);

        Assert.Null(scanner.ResolveRoot(inside));
        Assert.Null(scanner.ResolveRoot(_folder.PathOf("link")));
        Assert.Equal(similar, scanner.ResolveRoot(similar));
        Assert.Null(new DuplicateScanner().ResolveRoot(Environment.SystemDirectory));
        Assert.Null(new DuplicateScanner().ResolveRoot(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)));
    }

    [Fact]
    public async Task Finds_empty_files_and_outermost_empty_folders()
    {
        _folder.CreateFile("empty.txt", []);
        _folder.CreateFile(@"python\__init__.py", []);
        _folder.CreateFile(@"photos\.nomedia", []);
        _folder.CreateFolder(@"outer\middle\inner");
        File.SetAttributes(_folder.CreateFile(@"music\desktop.ini", [1]), FileAttributes.Hidden | FileAttributes.System);
        TestFolder.MakeLink("/J", Path.Combine(_folder.CreateFolder("links"), "link"), _folder.PathOf("outer"));

        var result = await Scan();

        Assert.Equal([_folder.PathOf("empty.txt")], result.EmptyFiles.Select(i => i.Path));
        Assert.Equal([_folder.PathOf("outer")], result.EmptyFolders.Select(i => i.Path));
    }

    [Fact]
    public async Task Recent_empty_items_are_left_alone()
    {
        _folder.CreateFile("empty.txt", []);
        _folder.CreateFolder("folder");

        var result = await new DuplicateScanner(Protected).ScanAsync([_folder.Root]);

        Assert.Empty(result.EmptyFiles);
        Assert.Empty(result.EmptyFolders);
    }

    [Fact]
    public async Task Recycles_only_the_chosen_copies()
    {
        Create("a.bin", 1);
        Create("b.bin", 1);
        Create("c.bin", 1);
        var group = Assert.Single((await Scan()).Groups);

        var report = await Clean(new DuplicateSelection(group, [group.Files[1]]));

        Assert.Equal([group.Files[1].Path], _recycler.Recycled);
        Assert.Equal((1, 5000L), (report.RecycledCount, report.RecycledBytes));
        Assert.Empty(report.Kept);
    }

    [Fact]
    public async Task Never_recycles_every_copy()
    {
        Create("a.bin", 1);
        Create("b.bin", 1);
        var group = Assert.Single((await Scan()).Groups);

        var report = await Clean(new DuplicateSelection(group, group.Files));

        Assert.Empty(_recycler.Recycled);
        Assert.All(report.Kept, k => Assert.Equal(KeepReason.LastCopy, k.Reason));
    }

    [Theory]
    [InlineData("changed")]
    [InlineData("deleted")]
    [InlineData("busy")]
    public async Task Copies_stay_when_the_original_is_not_certain(string problem)
    {
        Create("a.bin", 1);
        Create("b.bin", 1);
        var group = Assert.Single((await Scan()).Groups);
        var original = group.Files[0].Path;
        using var writer = problem == "busy" ? new FileStream(original, FileMode.Open, FileAccess.Write, FileShare.ReadWrite) : null;
        if (problem == "deleted")
            File.Delete(original);
        if (problem == "changed")
            File.WriteAllBytes(original, new byte[5000]);

        var report = await Clean(new DuplicateSelection(group, [group.Files[1]]));

        Assert.Empty(_recycler.Recycled);
        Assert.Equal(KeepReason.LastCopy, Assert.Single(report.Kept).Reason);
    }

    [Fact]
    public async Task Original_is_locked_while_copies_are_recycled()
    {
        Create("a.bin", 1);
        Create("b.bin", 1);
        var group = Assert.Single((await Scan()).Groups);
        var original = group.Files[0].Path;
        var wasLocked = false;
        _recycler.Before = () =>
        {
            Assert.Throws<IOException>(() => File.Delete(original));
            Assert.Throws<IOException>(() => File.WriteAllText(original, ""));
            wasLocked = true;
        };

        await Clean(new DuplicateSelection(group, [group.Files[1]]));

        Assert.True(wasLocked);
    }

    [Fact]
    public async Task Changed_or_busy_copy_stays()
    {
        Create("a.bin", 1);
        Create("b.bin", 1);
        Create("c.bin", 1);
        var group = Assert.Single((await Scan()).Groups);
        File.WriteAllBytes(group.Files[1].Path, new byte[5000]);
        using var reader = new FileStream(group.Files[2].Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

        var report = await Clean(new DuplicateSelection(group, [group.Files[1], group.Files[2]]));

        Assert.Empty(_recycler.Recycled);
        Assert.Equal([KeepReason.Changed, KeepReason.InUse], report.Kept.Select(k => k.Reason));
    }

    [Fact]
    public async Task Copy_path_that_now_leads_to_another_file_stays()
    {
        Create(@"one\a.bin", 1);
        Create(@"two\a.bin", 1);
        Create(@"three\a.bin", 1);
        var group = Assert.Single((await Scan()).Groups);
        // Папку третьей копии заменили ссылкой на папку второй: «копия» — это теперь другой файл.
        var folder = Path.GetDirectoryName(group.Files[2].Path)!;
        Directory.Delete(folder, recursive: true);
        TestFolder.MakeLink("/J", folder, Path.GetDirectoryName(group.Files[1].Path)!);

        var report = await Clean(new DuplicateSelection(group, [group.Files[2]]));

        Assert.Empty(_recycler.Recycled);
        Assert.Equal(KeepReason.Changed, Assert.Single(report.Kept).Reason);
    }

    [Fact]
    public async Task Empty_items_that_got_content_stay()
    {
        var file = _folder.CreateFile("empty.txt", []);
        _folder.CreateFile("still empty.txt", []);
        _folder.CreateFolder(@"outer\inner");
        var result = await Scan();
        File.WriteAllText(file, "важное");
        _folder.CreateFile(@"outer\inner\new.txt", [1]);

        var report = await new DuplicateCleaner(_recycler, Protected, _folder).CleanAsync([], [.. result.EmptyFiles, .. result.EmptyFolders]);

        Assert.Equal([_folder.PathOf("still empty.txt")], _recycler.Recycled);
        Assert.Equal(2, report.Kept.Count);
    }

    [Fact]
    public async Task Empty_items_reached_through_a_new_link_stay()
    {
        _folder.CreateFile(@"chosen\empty.txt", []);
        _folder.CreateFolder(@"chosen\empty folder");
        var items = await Scan(_folder.PathOf("chosen"));
        // На месте выбранной папки теперь ссылка на другую, где лежит то же самое.
        _folder.CreateFile(@"other\empty.txt", []);
        _folder.CreateFolder(@"other\empty folder");
        TestFolder.Delete(_folder.PathOf("chosen"));
        TestFolder.MakeLink("/J", _folder.PathOf("chosen"), _folder.PathOf("other"));

        var report = await new DuplicateCleaner(_recycler, Protected, _folder).CleanAsync([], [.. items.EmptyFiles, .. items.EmptyFolders]);

        Assert.Empty(_recycler.Recycled);
        Assert.Equal([KeepReason.Changed, KeepReason.Changed], report.Kept.Select(k => k.Reason));
    }

    [Theory]
    [InlineData(RecycleStatus.TooLarge, KeepReason.TooLarge)]
    [InlineData(RecycleStatus.NoRecycleBin, KeepReason.NoRecycleBin)]
    public async Task Recycle_bin_problem_is_reported(RecycleStatus status, KeepReason reason)
    {
        Create("a.bin", 1);
        Create("b.bin", 1);
        var group = Assert.Single((await Scan()).Groups);
        _recycler.Status = status;

        var report = await Clean(new DuplicateSelection(group, [group.Files[1]]));

        Assert.Equal(reason, Assert.Single(report.Kept).Reason);
        Assert.Equal(0, report.RecycledBytes);
    }

    private string Create(string relativePath, byte fill)
    {
        var content = new byte[5000];
        Array.Fill(content, fill);
        return _folder.CreateFile(relativePath, content);
    }

    private IEnumerable<string> Names(DuplicateGroup group) => group.Files.Select(f => Path.GetRelativePath(_folder.Root, f.Path));

    private Task<DuplicateScanResult> Scan(params string[] roots) =>
        new DuplicateScanner(Protected, _folder).ScanAsync(roots.Length > 0 ? roots : [_folder.Root]);

    private Task<RecycleReport> Clean(DuplicateSelection selection) =>
        new DuplicateCleaner(_recycler, Protected, _folder).CleanAsync([selection], []);

    private sealed class FakeRecycler : IRecycler
    {
        public List<string> Recycled { get; } = [];
        public RecycleStatus Status { get; set; }
        public Action? Before { get; set; }

        public RecycleStatus Recycle(string path, long size)
        {
            Before?.Invoke();
            if (Status == RecycleStatus.Ok)
                Recycled.Add(path);
            return Status;
        }
    }
}

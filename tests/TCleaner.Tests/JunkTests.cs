using System.Diagnostics;
using TCleaner.Core.Junk;

namespace TCleaner.Tests;

/// <summary>
/// Поиск и удаление мусора. Каждый тест работает в собственной временной папке, а «сегодня» для
/// программы наступает через десять дней, поэтому только что созданные файлы считаются старыми.
/// </summary>
public sealed class JunkTests : IDisposable
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow.AddDays(10);

    private readonly string _base = Directory.CreateTempSubdirectory("TCleanerJunk-").FullName;
    private readonly string _temp;
    private readonly string _precious;
    private readonly FixedTime _time = new(Now);

    public JunkTests()
    {
        _temp = Path.Combine(_base, "Temp");
        Directory.CreateDirectory(_temp);
        _precious = CreateFile(@"Documents\precious.txt");
    }

    public void Dispose() => TestFolder.Delete(_base);

    [Fact]
    public async Task Deletes_old_items_and_nothing_else()
    {
        CreateFile(@"Temp\old.tmp", 100_000);
        CreateFile(@"Temp\setup\a\b.tmp");

        var report = await CleanAll(TempLocation());

        Assert.Equal(2, report.DeletedFileCount);
        Assert.True(report.FreedBytes >= 100_000);
        Assert.Empty(report.Skipped);
        Assert.True(Directory.Exists(_temp));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_temp));
        Assert.True(File.Exists(_precious));
    }

    [Fact]
    public async Task Scanning_deletes_nothing()
    {
        var file = CreateFile(@"Temp\old.tmp", 100_000);

        var result = await Scan(TempLocation());

        Assert.Equal("old.tmp", Assert.Single(result.Items).Title);
        Assert.True(result.Size >= 100_000);
        Assert.True(File.Exists(file));
    }

    [Fact]
    public async Task One_recent_file_protects_the_whole_folder()
    {
        CreateFile(@"Temp\setup\old.tmp");
        MakeRecent(CreateFile(@"Temp\setup\deep\new.tmp"));

        var result = await Scan(TempLocation());

        Assert.Empty(result.Items);
        Assert.Equal(1, result.RecentItemCount);
    }

    [Fact]
    public async Task Old_modification_date_of_a_new_file_is_not_enough()
    {
        // Так выглядит только что распакованный архив.
        var file = CreateFile(@"Temp\unpacked.dll");
        File.SetLastWriteTimeUtc(file, new DateTime(2015, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        var category = new JunkCategory("", "", [TempLocation()]);
        var result = Assert.Single(await new JunkScanner().ScanAsync([category]));

        Assert.Empty(result.Items);
        Assert.Equal(1, result.RecentItemCount);
    }

    [Fact]
    public async Task Folder_that_changed_recently_is_protected()
    {
        CreateFile(@"Temp\moved\old.tmp");
        Directory.SetLastWriteTimeUtc(Path.Combine(_temp, "moved"), Now.UtcDateTime.AddHours(-1));

        Assert.Empty((await Scan(TempLocation())).Items);
    }

    [Fact]
    public async Task Open_file_protects_the_whole_folder()
    {
        var free = CreateFile(@"Temp\app\a.tmp");
        var busy = CreateFile(@"Temp\app\z.tmp");
        // Самый «разрешающий» режим: обычное удаление такой файл не остановило бы.
        using var stream = new FileStream(busy, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

        var report = await CleanAll(TempLocation());

        Assert.Equal(SkipReason.InUse, Assert.Single(report.Skipped).Reason);
        Assert.Equal(0, report.DeletedFileCount);
        Assert.True(File.Exists(free));
        Assert.True(File.Exists(busy));
    }

    [Fact]
    public async Task Running_program_protects_its_folder()
    {
        var data = CreateFile(@"Temp\app\data.bin");
        var program = Path.Combine(_temp, "app", "ping.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "ping.exe"), program);
        using var process = Process.Start(new ProcessStartInfo(program, "-n 60 127.0.0.1") { CreateNoWindow = true, RedirectStandardOutput = true })!;
        try
        {
            var report = await CleanAll(TempLocation());

            Assert.Equal(SkipReason.InUse, Assert.Single(report.Skipped).Reason);
            Assert.True(File.Exists(data));
            Assert.True(File.Exists(program));
        }
        finally
        {
            process.Kill();
            await process.WaitForExitAsync();
        }
    }

    [Fact]
    public async Task Link_inside_junk_does_not_lead_outside()
    {
        CreateFile(@"Temp\setup\old.tmp");
        CreateJunction(Path.Combine(_temp, "setup", "link"), Path.GetDirectoryName(_precious)!);
        CreateJunction(Path.Combine(_temp, "link"), Path.GetDirectoryName(_precious)!);

        var report = await CleanAll(TempLocation());

        Assert.Equal(1, report.DeletedFileCount);
        Assert.True(File.Exists(_precious));
    }

    [Fact]
    public async Task Folder_replaced_with_a_link_after_the_scan_is_not_followed()
    {
        CreateFile(@"Temp\setup\sub\precious.txt");
        CreateFile(@"Temp\other\precious.txt");
        var items = (await Scan(TempLocation())).Items;
        // Подменяем и вложенную папку, и папку самого пункта: внутри файл с тем же именем.
        foreach (var folder in new[] { @"setup\sub", "other" })
        {
            Directory.Delete(Path.Combine(_temp, folder), recursive: true);
            CreateJunction(Path.Combine(_temp, folder), Path.GetDirectoryName(_precious)!);
        }

        var report = await Clean(items);

        Assert.Equal(0, report.DeletedFileCount);
        Assert.Contains(report.Skipped, s => s.Item.Title == "other" && s.Reason == SkipReason.Unsafe);
        Assert.True(File.Exists(_precious));
    }

    [Fact]
    public async Task Location_that_is_a_link_is_ignored()
    {
        CreateFile(@"Temp\precious.txt");
        var items = (await Scan(TempLocation())).Items;
        Directory.Delete(_temp, recursive: true);
        CreateJunction(_temp, Path.GetDirectoryName(_precious)!);

        Assert.Empty((await Scan(TempLocation())).Items);
        var report = await Clean(items);

        Assert.Equal(SkipReason.Unsafe, Assert.Single(report.Skipped).Reason);
        Assert.True(File.Exists(_precious));
    }

    [Fact]
    public async Task Item_changed_after_the_scan_is_kept()
    {
        var modified = CreateFile(@"Temp\modified.tmp");
        CreateFile(@"Temp\extended\a.tmp");
        var items = (await Scan(TempLocation())).Items;
        MakeRecent(modified);
        CreateFile(@"Temp\extended\b.tmp");

        var report = await Clean(items);

        Assert.Equal(0, report.DeletedFileCount);
        Assert.All(report.Skipped, s => Assert.Equal(SkipReason.Changed, s.Reason));
        Assert.Equal(2, report.Skipped.Count);
    }

    [Fact]
    public async Task Read_only_file_protects_the_whole_folder()
    {
        var file = CreateFile(@"Temp\app\a.tmp");
        File.SetAttributes(CreateFile(@"Temp\app\z.tmp"), FileAttributes.ReadOnly);

        var report = await CleanAll(TempLocation());

        Assert.Equal(SkipReason.NoAccess, Assert.Single(report.Skipped).Reason);
        Assert.True(File.Exists(file));
    }

    [Fact]
    public async Task Only_chosen_items_are_deleted()
    {
        var chosen = CreateFile(@"Temp\chosen.tmp");
        var other = CreateFile(@"Temp\other.tmp");
        var items = (await Scan(TempLocation())).Items;

        await Clean([.. items.Where(i => i.Title == "chosen.tmp")]);

        Assert.False(File.Exists(chosen));
        Assert.True(File.Exists(other));
    }

    [Fact]
    public async Task Cancelled_cleaning_deletes_nothing_more()
    {
        var file = CreateFile(@"Temp\old.tmp");
        var items = (await Scan(TempLocation())).Items;

        var report = await new JunkCleaner(_time, _ => false).CleanAsync(items, null, new CancellationToken(true));

        Assert.True(report.WasCancelled);
        Assert.True(File.Exists(file));
    }

    [Fact]
    public async Task Deletes_files_with_long_paths()
    {
        CreateFile(@"Temp\" + string.Join('\\', Enumerable.Repeat(new string('d', 60), 6)) + @"\f.tmp");

        var report = await CleanAll(TempLocation());

        Assert.Equal(1, report.DeletedFileCount);
        Assert.Empty(Directory.EnumerateFileSystemEntries(_temp));
    }

    [Fact]
    public async Task Catalog_cleans_browser_cache_but_keeps_personal_data()
    {
        const string profile = @"Local\Google\Chrome\User Data\Default\";
        var cache = new[] { CreateFile(profile + @"Cache\Cache_Data\data_0"), CreateFile(profile + @"Code Cache\js\index"), CreateFile(profile + @"GPUCache\data_1") };
        var personal = new[]
        {
            "Login Data", "History", "Bookmarks", "Preferences", @"Network\Cookies", @"Local Storage\leveldb\1.log",
            @"IndexedDB\site\1.log", @"Extensions\id\main.js", @"Service Worker\CacheStorage\1",
        }.Select(p => CreateFile(profile + p)).ToList();
        personal.Add(CreateFile(@"Local\Google\Chrome\User Data\Local State"));
        personal.Add(CreateFile(@"Local\Google\Chrome\User Data\Snapshots\Default\Cache\x"));

        var items = (await ScanCatalog()).SelectMany(r => r.Items).ToList();
        Assert.Equal(3, items.Count);

        var whileRunning = await new JunkCleaner(_time, name => name == "chrome").CleanAsync(items);
        Assert.All(whileRunning.Skipped, s => Assert.Equal(SkipReason.AppRunning, s.Reason));
        Assert.All(cache, f => Assert.True(File.Exists(f)));

        await Clean(items);
        Assert.All(cache, f => Assert.False(File.Exists(f)));
        Assert.All(personal, f => Assert.True(File.Exists(f), f));
    }

    [Fact]
    public async Task Catalog_takes_only_thumbnails_from_the_explorer_folder()
    {
        const string explorer = @"Local\Microsoft\Windows\Explorer\";
        var thumbnails = CreateFile(explorer + "thumbcache_256.db");
        var others = new[] { CreateFile(explorer + "iconcache_256.db"), CreateFile(explorer + "settings.dat"), CreateFile(explorer + @"sub\thumbcache_1.db") };

        await Clean([.. (await ScanCatalog()).SelectMany(r => r.Items)]);

        Assert.False(File.Exists(thumbnails));
        Assert.All(others, f => Assert.True(File.Exists(f), f));
    }

    [Fact]
    public async Task Catalog_ignores_everything_it_does_not_know()
    {
        string[] unknown =
        [
            @"Local\SomeGame\Saves\1.sav", @"Local\Telegram\cache\1", @"Local\Packages\app\TempState\1", @"Local\big.iso",
            @"ProgramData\App\cache\1", @"ProgramData\Microsoft\Windows\WER\1", @"Windows\System32\a.dll", @"Windows\Installer\a.msi",
        ];
        foreach (var path in unknown)
            CreateFile(path);

        Assert.Empty((await ScanCatalog()).SelectMany(r => r.Items));
    }

    [Fact]
    public void Catalog_for_this_computer_stays_inside_known_folders()
    {
        var paths = SystemPaths.Current;
        var locations = JunkCatalog.Create(paths).SelectMany(c => c.Locations).ToList();

        Assert.NotEmpty(locations);
        Assert.All(locations, l => Assert.True(
            l.Root.StartsWith(paths.LocalAppData + "\\", StringComparison.OrdinalIgnoreCase)
            || l.Root.StartsWith(paths.ProgramData + @"\Microsoft\Windows\WER\Report", StringComparison.OrdinalIgnoreCase)
            || l.Root.Equals(paths.Windows + @"\Temp", StringComparison.OrdinalIgnoreCase), l.Root));
    }

    private JunkLocation TempLocation() => new(_temp, "Temp", JunkGrouping.EachEntry) { MinAge = TimeSpan.FromDays(2) };

    private async Task<JunkScanResult> Scan(JunkLocation location) =>
        Assert.Single(await new JunkScanner(_time).ScanAsync([new JunkCategory("", "", [location])]));

    private Task<IReadOnlyList<JunkScanResult>> ScanCatalog() => new JunkScanner(_time).ScanAsync(JunkCatalog.Create(
        new SystemPaths(Path.Combine(_base, "Local"), Path.Combine(_base, "ProgramData"), Path.Combine(_base, "Windows"))));

    private Task<CleanReport> Clean(IReadOnlyList<JunkItem> items) => new JunkCleaner(_time, _ => false).CleanAsync(items);

    private async Task<CleanReport> CleanAll(JunkLocation location) => await Clean((await Scan(location)).Items);

    private string CreateFile(string relativePath, int size = 10)
    {
        var path = Path.Combine(_base, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[size]);
        return path;
    }

    private static void MakeRecent(string file) => File.SetLastWriteTimeUtc(file, Now.UtcDateTime.AddHours(-1));

    private static void CreateJunction(string link, string target)
    {
        using var process = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"") { CreateNoWindow = true, RedirectStandardOutput = true })!;
        process.WaitForExit();
        Assert.NotNull(new DirectoryInfo(link).LinkTarget);
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}

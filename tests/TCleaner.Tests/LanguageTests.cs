using System.Reflection;
using System.Text.RegularExpressions;
using TCleaner.Core;
using TCleaner.Core.Junk;

namespace TCleaner.Tests;

/// <summary>Язык общий для всей программы, поэтому все зависящие от него тесты собраны в одном классе.</summary>
public sealed partial class LanguageTests : IDisposable
{
    private readonly Language _before = AppLanguage.Current;

    public void Dispose() => AppLanguage.Current = _before;

    [Theory]
    [InlineData(0, "0 Б", "0 B")]
    [InlineData(999, "999 Б", "999 B")]
    [InlineData(1024, "1,0 КБ", "1.0 KB")]
    [InlineData(1536, "1,5 КБ", "1.5 KB")]
    [InlineData(150L * 1024 * 1024, "150 МБ", "150 MB")]
    [InlineData(1023L * 1024 * 1024, "1,0 ГБ", "1.0 GB")]
    [InlineData(12L * 1024 * 1024 * 1024, "12,0 ГБ", "12.0 GB")]
    public void Sizes_look_like_in_explorer(long bytes, string russian, string english)
    {
        Assert.Equal(russian, In(Language.Russian, () => SizeFormatter.Format(bytes)));
        Assert.Equal(english, In(Language.English, () => SizeFormatter.Format(bytes)));
    }

    [Fact]
    public void Numbers_follow_the_language()
    {
        Assert.Equal("1 234 567", In(Language.Russian, () => SizeFormatter.FormatCount(1234567)).Replace('\u00A0', ' '));
        Assert.Equal("1,234,567", In(Language.English, () => SizeFormatter.FormatCount(1234567)));
        Assert.Equal(("12,5 %", "<0,1 %"), In(Language.Russian, () => (Strings.Percent(12.5), Strings.Percent(0.01))));
        Assert.Equal(("12.5%", "<0.1%"), In(Language.English, () => (Strings.Percent(12.5), Strings.Percent(0.01))));
    }

    public static TheoryData<string> TextNames() => [.. Members().Select(m => m.Name)];

    [Theory]
    [MemberData(nameof(TextNames))]
    public void Every_text_exists_in_both_languages(string name)
    {
        var member = Members().Single(m => m.Name == name);
        var russian = In(Language.Russian, () => Read(member));
        var english = In(Language.English, () => Read(member));

        Assert.Matches(Cyrillic(), russian);
        Assert.False(string.IsNullOrWhiteSpace(english));
        Assert.DoesNotMatch(Cyrillic(), english);
    }

    [Fact]
    public void Junk_catalog_exists_in_both_languages()
    {
        using var folder = new TestFolder();
        foreach (var browser in new[] { @"Google\Chrome", @"Yandex\YandexBrowser" })
            folder.CreateFolder($@"{browser}\User Data\Default");
        folder.CreateFolder(@"Mozilla\Firefox\Profiles\main");
        var catalog = JunkCatalog.Create(new SystemPaths(folder.Root, folder.Root, folder.Root));
        var texts = catalog.SelectMany(c => new[] { c.Title, c.Description })
            .Concat(catalog.SelectMany(c => c.Locations).SelectMany(l => new[] { l.Title, l.AppName })).OfType<LocalizedText>().ToList();

        Assert.Contains(texts, t => t.English.StartsWith("Yandex Browser: ", StringComparison.Ordinal));
        Assert.All(texts, t => Assert.DoesNotMatch(Cyrillic(), In(Language.English, t.ToString)));
        Assert.All(catalog, c => Assert.Matches(Cyrillic(), In(Language.Russian, c.Title.ToString)));
    }

    private static IEnumerable<MethodInfo> Members() => typeof(Strings).GetMethods(BindingFlags.Public | BindingFlags.Static)
        .Where(m => m.ReturnType == typeof(string) && m.Name is not (nameof(Strings.Join) or nameof(Strings.Labeled) or nameof(Strings.Percent)));

    /// <summary>Вызывает текст с пробными значениями; ненулевые числа и true включают все его части.</summary>
    private static string Read(MethodInfo method) => (string)method.Invoke(null, [.. method.GetParameters().Select(p => p.ParameterType switch
    {
        var t when t == typeof(long) => 5000L,
        var t when t == typeof(int) => (object)5000,
        var t when t == typeof(bool) => true,
        var t when t == typeof(TimeSpan) => TimeSpan.FromSeconds(1.5),
        _ => "X",
    })])!;

    private static T In<T>(Language language, Func<T> read)
    {
        AppLanguage.Current = language;
        return read();
    }

    [GeneratedRegex("[А-Яа-яЁё]")]
    private static partial Regex Cyrillic();
}

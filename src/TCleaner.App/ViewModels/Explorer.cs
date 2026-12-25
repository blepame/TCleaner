using System.Diagnostics;

namespace TCleaner.App.ViewModels;

internal static class Explorer
{
    // Кавычек в именах файлов Windows не бывает, поэтому путь достаточно взять в кавычки.
    public static void Reveal(string path) => Start($"/select,\"{path}\"");

    public static void OpenRecycleBin() => Start("shell:RecycleBinFolder");

    private static void Start(string arguments)
    {
        using var process = Process.Start("explorer.exe", arguments);
    }
}

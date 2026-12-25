using System.IO;
using System.Windows.Input;
using Microsoft.Win32;
using TCleaner.Core;

namespace TCleaner.App.ViewModels;

public sealed class DriveRow(string path, string title, long free, long total)
{
    public string Path { get; } = path;

    public string Title { get; } = title;

    public string Details => Strings.DriveSpace(free, total);

    public double UsedPercent { get; } = 100.0 * (total - free) / total;
}

public sealed class StartViewModel
{
    public StartViewModel(Action<string> startScan, string? message = null)
    {
        Message = message;
        Drives = LoadDrives();
        ScanDrive = new Command(path => startScan((string)path!));
        PickFolder = new Command(() =>
        {
            var dialog = new OpenFolderDialog { Title = Strings.ChooseFolderTitle };
            if (dialog.ShowDialog() == true)
                startScan(dialog.FolderName);
        });
    }

    public string? Message { get; }

    public IReadOnlyList<DriveRow> Drives { get; }

    public ICommand ScanDrive { get; }

    public ICommand PickFolder { get; }

    private static List<DriveRow> LoadDrives()
    {
        var rows = new List<DriveRow>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.DriveType is not (DriveType.Fixed or DriveType.Removable) || !drive.IsReady || drive.TotalSize == 0)
                    continue;

                var letter = drive.Name.TrimEnd('\\');
                rows.Add(new DriveRow(
                    drive.Name,
                    string.IsNullOrWhiteSpace(drive.VolumeLabel) ? letter : $"{letter}  {drive.VolumeLabel}",
                    drive.TotalFreeSpace,
                    drive.TotalSize));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Диск отключили в этот момент или он заблокирован: просто не показываем его.
            }
        }

        return rows;
    }
}

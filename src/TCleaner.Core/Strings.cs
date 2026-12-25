namespace TCleaner.Core;

/// <summary>
/// Все тексты интерфейса: сначала русский, затем английский. Тексты вычисляются при каждом
/// обращении, поэтому после смены языка их достаточно прочитать заново.
/// </summary>
public static class Strings
{
    private const string Separator = "   ·   ";

    // Общее
    public static string Cancel => T("Отмена", "Cancel");
    public static string Stop => T("Остановить", "Stop");
    public static string Done => T("Готово", "Done");
    public static string Back => T("Назад", "Back");
    public static string ShowInExplorer => T("Показать в Проводнике", "Show in File Explorer");
    public static string RecycleBin => T("Корзина", "Recycle Bin");
    public static string NoAccess => T("нет доступа", "no access");
    public static string InUse => T("используется другой программой", "in use by another program");
    public static string LeftInPlace => T("Осталось на месте", "Left in place");
    public static string InterfaceLanguage => T("Язык", "Language");

    // Разделы
    public static string Overview => T("Обзор", "Overview");
    public static string Junk => T("Мусор", "Junk");
    public static string Duplicates => T("Дубликаты", "Duplicates");

    // Обзор
    public static string StartTitle => T("Что занимает место?", "What is taking up space?");
    public static string StartNote => T(
        "Выберите диск. Программа только посчитает размеры и ничего не изменит.",
        "Choose a drive. The program only measures sizes and changes nothing.");
    public static string ChooseFolder => T("Выбрать папку…", "Choose a folder…");
    public static string ChooseFolderTitle => T("Выберите папку для сканирования", "Choose a folder to scan");
    public static string ScanAgain => T("Сканировать снова", "Scan again");
    public static string ToDrives => T("К дискам", "Drives");
    public static string FolderContents => T("Содержимое папки", "Folder contents");
    public static string EmptyOrNoAccess => T("Здесь пусто или нет доступа", "Empty or not accessible");
    public static string DriveSpace(long free, long total) => T(
        $"Свободно {Size(free)} из {Size(total)}",
        $"{Size(free)} free of {Size(total)}");
    public static string Scanning(string path) => T($"Сканирование {path}", $"Scanning {path}");
    public static string ScanDetails(long files, TimeSpan elapsed) => Join(Files(files), Seconds(elapsed, "0"));
    public static string SmallFiles(long count) => T($"Мелкие файлы: {Count(count)}", $"Small files: {Count(count)}");
    public static string ScanSummary(long files, long folders, TimeSpan elapsed, long unreadable) => Join(
        Files(files),
        T($"Папок: {Count(folders)}", $"Folders: {Count(folders)}"),
        T($"Сканирование: {Seconds(elapsed, "0.0")}", $"Scan time: {Seconds(elapsed, "0.0")}"),
        unreadable > 0 ? T($"Нет доступа к папкам: {Count(unreadable)}", $"Folders without access: {Count(unreadable)}") : null);
    public static string FolderNotFound(string path) => T($"Папка не найдена: {path}", $"Folder not found: {path}");
    public static string ScanFailed(string? reason) => T($"Сканирование прервано из-за ошибки: {reason}", $"The scan stopped because of an error: {reason}");

    // Мусор
    public static string SearchingJunk => T("Поиск мусора", "Looking for junk");
    public static string SelectedForCleaning => T("Выбрано для очистки", "Selected for cleaning");
    public static string CheckAgain => T("Проверить снова", "Check again");
    public static string CleanAction => T("Очистить…", "Clean…");
    public static string WillAskFirst => T("Перед удалением программа спросит подтверждение", "You will be asked to confirm before anything is deleted");
    public static string RecycleBinNote => T("Файлы, которые вы уже удалили сами", "Files you have already deleted yourself");
    public static string AdminOnly => T("Часть видна только администратору", "Some items are visible only to an administrator");
    public static string Cleaning => T("Очистка", "Cleaning");
    public static string Delete => T("Удалить", "Delete");
    public static string DeleteNote => T(
        "Файлы удалятся сразу, минуя корзину. Вернуть их не получится.",
        "Files are deleted permanently, bypassing the Recycle Bin. They cannot be restored.");
    public static string Freed => T("Освобождено", "Freed");
    public static string ChangedAfterCheck => T("изменилось после проверки", "changed after the check");
    public static string LinkInside => T("внутри ссылка на другое место", "contains a link to another location");
    public static string BinChanged => T("содержимое изменилось после проверки", "contents changed after the check");
    public static string BinFailed => T("не удалось очистить", "could not be emptied");
    public static string OpenCategory(string title) => T($"Открыть: {title}", $"Open: {title}");
    public static string AppIsRunning(object? app) => T($"{app} запущен", $"{app} is running");
    public static string CloseToClean(string apps) => T($"Чтобы очистить, закройте: {apps}", $"To clean, close: {apps}");
    public static string CloseFirst(object? app) => T($"сначала закройте {app}", $"close {app} first");
    public static string RecentSkipped(long count) => T($"Недавних пропущено: {Count(count)}", $"Recent items skipped: {Count(count)}");
    public static string DeleteQuestion(long size) => T($"Удалить {Size(size)}?", $"Delete {Size(size)}?");
    public static string Partly(string title) => T($"{title} (частично)", $"{title} (partly)");
    public static string DeletedFiles(long count) => T($"Удалено файлов: {Count(count)}", $"Files deleted: {Count(count)}");
    public static string CleanSummary(long files, bool binEmptied, bool stopped) => Join(
        DeletedFiles(files),
        binEmptied ? T("Корзина очищена", "Recycle Bin emptied") : null,
        stopped ? T("Очистка остановлена", "Cleaning stopped") : null);

    // Дубликаты
    public static string WhereToSearch => T("Где искать?", "Where to look?");
    public static string WhereToSearchNote => T(
        "Программа найдёт файлы с одинаковым содержимым, пустые файлы и пустые папки. Программы, игры Steam, проекты с Git и скрытые папки пропускаются.",
        "Finds files with identical contents, empty files and empty folders. Programs, Steam games, Git projects and hidden folders are skipped.");
    public static string AddFolder => T("Добавить папку…", "Add a folder…");
    public static string AddFolderTitle => T("Где ещё искать?", "Where else to look?");
    public static string FolderRejected => T(
        "Эту папку проверить нельзя: она недоступна или нужна Windows и программам.",
        "This folder cannot be searched: it is not accessible, or Windows and programs need it.");
    public static string Find => T("Найти", "Find");
    public static string SearchingDuplicates => T("Поиск дубликатов", "Looking for duplicates");
    public static string OtherFolders => T("Другие папки", "Other folders");
    public static string SelectedForBin => T("Выбрано для корзины", "Selected for the Recycle Bin");
    public static string MarkExtra => T("Отметить лишние", "Select extras");
    public static string MarkAll => T("Отметить все", "Select all");
    public static string MarkNote => T("Среди дубликатов самый старый файл останется", "The oldest file of each group of duplicates is kept");
    public static string Unmark => T("Снять", "Clear");
    public static string ToBinAction => T("В корзину…", "Recycle…");
    public static string OneCopyStays => T("Хотя бы одна копия всегда остаётся", "At least one copy is always kept");
    public static string FoundItems => T("Найденное", "Found items");
    public static string NothingFound => T("Ничего не нашлось", "Nothing found");
    public static string ToBinQuestion => T("Отправить в корзину?", "Move to the Recycle Bin?");
    public static string ToBinNote => T(
        "Файлы можно будет вернуть. Место освободится, когда вы очистите корзину.",
        "Files can be restored. The space is freed once you empty the Recycle Bin.");
    public static string ToBin => T("В корзину", "Recycle");
    public static string MovingToBin => T("Перенос в корзину", "Moving to the Recycle Bin");
    public static string MovedToBin => T("Перенесено в корзину", "Moved to the Recycle Bin");
    public static string EmptyFiles => T("Пустые файлы", "Empty files");
    public static string EmptyFolders => T("Пустые папки", "Empty folders");
    public static string ChangedAfterSearch => T("изменилось после поиска", "changed after the search");
    public static string LastCopy => T("остающаяся копия изменилась или занята", "the copy to keep has changed or is in use");
    public static string TooLargeForBin => T("не помещается в корзину", "does not fit in the Recycle Bin");
    public static string NoRecycleBin => T("на этом диске нет корзины", "this drive has no Recycle Bin");
    public static string SystemFolder => T("системная папка", "system folder");
    public static string FilesViewed(long count) => T($"Просмотрено файлов: {Count(count)}", $"Files checked: {Count(count)}");
    public static string Comparing(long total) => T($"Сравнение содержимого, всего {Size(total)}", $"Comparing contents, {Size(total)} in total");
    public static string Copies(int count, long size) => T(
        $"Копий: {Count(count)}{Separator}по {Size(size)}",
        $"Copies: {Count(count)}{Separator}{Size(size)} each");
    public static string Unreadable(long count) => T($"Не удалось прочитать: {Count(count)}", $"Could not be read: {Count(count)}");
    public static string Moved(long count) => T($"Перенесено: {Count(count)}", $"Moved: {Count(count)}");
    public static string RecycleSummary(long count, bool stopped) => Join(
        T($"Файлов и папок: {Count(count)}", $"Files and folders: {Count(count)}"),
        stopped ? T("Остановлено", "Stopped") : null);

    public static string Labeled(string label, string value) => $"{label}: {value}";

    public static string Percent(double value) =>
        value is > 0 and < 0.1 ? T("<0,1 %", "<0.1%") : value.ToString("0.0", AppLanguage.Culture) + T(" %", "%");

    /// <summary>Соединяет части через точку, пропуская отсутствующие.</summary>
    public static string Join(params string?[] parts) => string.Join(Separator, parts.Where(p => !string.IsNullOrEmpty(p)));

    private static string T(string russian, string english) => AppLanguage.Current == Language.Russian ? russian : english;

    private static string Files(long count) => T($"Файлов: {Count(count)}", $"Files: {Count(count)}");

    private static string Seconds(TimeSpan time, string format) => time.TotalSeconds.ToString(format, AppLanguage.Culture) + T(" с", " s");

    private static string Size(long bytes) => SizeFormatter.Format(bytes);

    private static string Count(long count) => SizeFormatter.FormatCount(count);
}

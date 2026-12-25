namespace TCleaner.Core;

public static class SizeFormatter
{
    private static readonly string[] RussianUnits = ["Б", "КБ", "МБ", "ГБ", "ТБ", "ПБ"];
    private static readonly string[] EnglishUnits = ["B", "KB", "MB", "GB", "TB", "PB"];

    /// <summary>Размер в тех же единицах, что и в Проводнике (1 КБ = 1024 байта).</summary>
    public static string Format(long bytes)
    {
        var units = AppLanguage.Current == Language.Russian ? RussianUnits : EnglishUnits;
        double value = bytes;
        var unit = 0;
        // Порог 999,5, чтобы вместо «1023 МБ» получить «1,0 ГБ» и не показывать четырёхзначных чисел.
        while (value >= 999.5 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        var format = unit == 0 || value >= 99.95 ? "0" : "0.0";
        return value.ToString(format, AppLanguage.Culture) + " " + units[unit];
    }

    public static string FormatCount(long count) => count.ToString("N0", AppLanguage.Culture);
}

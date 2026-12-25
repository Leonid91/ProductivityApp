using System.Globalization;

namespace ProductivityApp.Finance.Services;

public enum Granularity { Month = 0, Year = 1, Range = 2 }

/// <summary>Date and period wording shared by the interface and the PDF reports.</summary>
public static class Formatting
{
    public static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");

    /// <summary>Date formats offered in the Date column menu. The first one is the default.</summary>
    public static readonly IReadOnlyList<string> DateFormats = ["DD month YYYY", "YYYY-MM-DD", "DD-MM-YYYY", "DD/MM/YYYY", "MM/DD/YYYY"];

    /// <summary>
    /// The ways of writing amounts, the first one the default: "$1,234.50" (North America), or "1 234,50 $" (France,
    /// Québec: a comma for the decimals, spaces between thousands, the symbol after).
    /// </summary>
    public static readonly IReadOnlyList<string> AmountFormats = ["1,234.50", "1 234,50"];

    private static readonly AsyncLocal<string?> AmountsWritten = new();

    /// <summary>Writes the amounts of <see cref="Money"/> in this way until disposed (a report being made).</summary>
    public static IDisposable WriteAmounts(string format)
    {
        var before = AmountsWritten.Value;
        AmountsWritten.Value = format;
        return new Restore(() => AmountsWritten.Value = before);
    }

    private sealed class Restore(Action restore) : IDisposable
    {
        public void Dispose() => restore();
    }

    private static bool CommaDecimals => AmountsWritten.Value == AmountFormats[1];

    /// <summary>A number written in English ("1,234.50"), in the way of writing amounts in use ("1 234,50").</summary>
    public static string Number(string english) =>
        CommaDecimals ? string.Create(english.Length, english, (to, from) => { for (var i = 0; i < from.Length; i++) to[i] = from[i] switch { ',' => '\u00A0', '.' => ',', var c => c }; }) : english;

    /// <summary>A share written in English ("88.50"), in the way of writing amounts in use, with its sign (88.50%, or 88,50 %).</summary>
    public static string Percent(string english) => Number(english) + (CommaDecimals ? "\u00A0%" : "%");

    public static string FormatDate(DateOnly d, string format) => format switch
    {
        "YYYY-MM-DD" => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        "DD-MM-YYYY" => d.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture),
        "DD/MM/YYYY" => d.ToString("dd'/'MM'/'yyyy", CultureInfo.InvariantCulture),
        "MM/DD/YYYY" => d.ToString("MM'/'dd'/'yyyy", CultureInfo.InvariantCulture),
        _ => d.ToString("dd MMMM yyyy", English),
    };

    /// <summary>
    /// "October, from Wednesday 1 to Friday 31, 2025" for a month,
    /// "2025, from Wednesday, January 1 to Wednesday, December 31" for a year,
    /// "From Sunday, January 1, 2023 to Wednesday, December 31, 2025" for any other range.
    /// </summary>
    public static string PeriodTitle(DateOnly from, DateOnly to, Granularity g)
    {
        string Day(DateOnly d) => d.ToString("dddd", English) + " " + d.Day.ToString(CultureInfo.InvariantCulture);
        string DayMonth(DateOnly d) => d.ToString("dddd, MMMM ", English) + d.Day.ToString(CultureInfo.InvariantCulture);
        // A whole month or a whole year is named alone ("October 2026", "2026").
        if (g == Granularity.Month && from.Year == to.Year && from.Month == to.Month)
            return from.Day == 1 && to.Day == DateTime.DaysInMonth(to.Year, to.Month)
                ? $"{from.ToString("MMMM", English)} {from.Year}"
                : $"{from.ToString("MMMM", English)}, from {Day(from)} to {Day(to)}, {from.Year}";
        if (g == Granularity.Year && from.Year == to.Year)
            return from is { Month: 1, Day: 1 } && to is { Month: 12, Day: 31 }
                ? from.Year.ToString(CultureInfo.InvariantCulture)
                : $"{from.Year}, from {DayMonth(from)} to {DayMonth(to)}";
        return $"From {DayMonth(from)}, {from.Year} to {DayMonth(to)}, {to.Year}";
    }

    /// <summary>
    /// Each currency's symbol, the table the interface writes amounts with (ui/src/currencySymbols.json): $, €, kr,
    /// Fr. for CHF...; the code when the currency has no symbol.
    /// </summary>
    private static readonly Dictionary<string, string> Symbols = ReadSymbols();

    private static Dictionary<string, string> ReadSymbols()
    {
        using var stream = typeof(Formatting).Assembly.GetManifestResourceStream("currencySymbols.json")
            ?? throw new InvalidOperationException("The table of currency symbols is missing from the engine.");
        return System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? [];
    }

    /// <summary>
    /// The symbol a report writes a currency with: the interface's, unless the report's font (Inter: Latin, Greek,
    /// Cyrillic and the currency signs) cannot draw it, then the code.
    /// </summary>
    public static string CurrencySymbol(string currency) =>
        Symbols.TryGetValue(currency, out var s) && s.All(c => c < '԰' || c is >= ' ' and <= '⃏') ? s : currency;

    /// <summary>
    /// An amount as the interface writes it: −$45.20, +$2,140.55 (with sign), Fr. 1,234.50 (a symbol ending with a letter,
    /// a dot or a slash is kept apart by a no-break space), two decimals (none when whole); or 1 234,50 € (see <see cref="AmountFormats"/>).
    /// </summary>
    public static string Money(decimal value, string currency, bool sign = false, bool whole = false)
    {
        var abs = Math.Abs(value).ToString(whole ? "#,##0" : "#,##0.00", CultureInfo.InvariantCulture);
        var prefix = value < 0 ? "−" : sign && value > 0 ? "+" : "";
        var symbol = CurrencySymbol(currency);
        if (CommaDecimals) return $"{prefix}{Number(abs)}\u00A0{symbol}";
        return char.IsLetter(symbol[^1]) || symbol[^1] is '.' or '/' ? $"{prefix}{symbol} {abs}" : $"{prefix}{symbol}{abs}";
    }

    public static DateOnly MonthEnd(int year, int month) => new(year, month, DateTime.DaysInMonth(year, month));
}

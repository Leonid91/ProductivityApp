using System.Globalization;
using System.Text.RegularExpressions;
using ProductivityApp.Finance.Text;

namespace ProductivityApp.Finance.Parsing;

/// <summary>
/// The day a card was really used, which French banks write in the label: "CB SHOP FACT 031025" (Caisse d'Epargne, Banque
/// Populaire), "RETRAIT DAB 0001234 051025 09H30", "CARTE 03/10/25 SHOP" (BoursoBank, Fortuneo), "PAIEMENT CB 0310 TOWN
/// SHOP" (CIC, Crédit Mutuel), "FACTURE CARTE DU 031025 SHOP" (BNP Paribas), "CARTE X1234 03/10 SHOP" (Société Générale),
/// "ACHAT CB SHOP 03.10.25" (La Banque Postale). The day printed beside it is the one the bank took the money: a few days
/// later, or, with a deferred debit card, one single day for a whole month of purchases.
/// </summary>
public static partial class PurchaseDates
{
    /// <summary>The most days between a purchase and its debit: a whole month, its debit early in the next one, and a late shop.</summary>
    public const int MaxDays = 100;

    /// <summary>Purchases of this many days taken on one day are those of a deferred debit card: no shop's delay spreads so far.</summary>
    private const int DeferredSpread = 10;

    [GeneratedRegex(@"\bFACT (?<d>\d{2})(?<m>\d{2})(?<y>\d{2})\b")]
    private static partial Regex Fact();

    [GeneratedRegex(@"^RETRAIT DAB\b.*?\b(?<d>\d{2})(?<m>\d{2})(?<y>\d{2}) \d{2}H\d{2}\b")]
    private static partial Regex Withdrawal();

    [GeneratedRegex(@"^FACTURE CARTE DU (?<d>\d{2})(?<m>\d{2})(?<y>\d{2})\b")]
    private static partial Regex Invoice();

    [GeneratedRegex(@"^(PAIEMENT CB|PAIEMENT PSC|ACHAT CB|RETRAIT DAB|RETRAIT CB) (?<d>\d{2})(?<m>\d{2})\b(?! ?/)")]
    private static partial Regex DayAndMonth();

    [GeneratedRegex(@"^(CARTE|CB|AVOIR|RETRAIT DAB|RETRAIT)( X\d{4})? (?<d>\d{2})/(?<m>\d{2})(/(?<y>\d{4}|\d{2}))?\b")]
    private static partial Regex Slashed();

    [GeneratedRegex(@"^(ACHAT CB|CB) .*\b(?<d>\d{2})[./](?<m>\d{2})[./](?<y>\d{2})\b")]
    private static partial Regex AfterShop();

    private static readonly Func<Regex>[] Forms = [Fact, Withdrawal, Invoice, DayAndMonth, Slashed, AfterShop];

    /// <summary>
    /// The day of the purchase or withdrawal written in <paramref name="label"/>, for one booked on <paramref name="booked"/>;
    /// null when the label has none, or one that cannot be the day of this debit (after it, or long before).
    /// </summary>
    public static DateOnly? Of(string label, DateOnly booked)
    {
        var folded = TextNorm.CollapseSpaces(TextNorm.Fold(label)).Trim();
        foreach (var form in Forms)
        {
            var m = form().Match(folded);
            if (m.Success) return Day(m, booked);
        }
        return null;
    }

    private static DateOnly? Day(Match m, DateOnly booked)
    {
        int Part(string name) => int.Parse(m.Groups[name].Value, CultureInfo.InvariantCulture);
        var (day, month) = (Part("d"), Part("m"));
        if (month is < 1 or > 12 || day < 1) return null;
        // Without a year: the last such day up to the debit ("2812" taken on 2 January is of the year before).
        var year = m.Groups["y"].Success ? Part("y") % 100 + 2000 : booked.Year - ((month, day).CompareTo((booked.Month, booked.Day)) > 0 ? 1 : 0);
        if (day > DateTime.DaysInMonth(year, month)) return null;
        var date = new DateOnly(year, month, day);
        return date <= booked && booked.DayNumber - date.DayNumber <= MaxDays ? date : null;
    }

    /// <summary>The purchases of a deferred debit card: many days of purchases taken from the account on one day.</summary>
    public static bool AreDeferred(IEnumerable<(DateOnly Date, DateOnly Booked)> purchases) =>
        purchases.GroupBy(p => p.Booked).Any(g => g.Select(p => p.Date).Distinct().Count() >= 3 && g.Max(p => p.Date.DayNumber) - g.Min(p => p.Date.DayNumber) >= DeferredSpread);
}

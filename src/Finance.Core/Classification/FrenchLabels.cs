using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace ProductivityApp.Finance.Classification;

/// <summary>
/// Reads what the label of a French statement names: the shop of a card purchase ("CB BOULANGERIE EXE FACT 041125",
/// "CARTE 06/12/24 GRAND FRAIS CB*5940", "PAIEMENT CB 0411 LYON FNAC") or the organisation of a debit or a transfer
/// ("PRLV SEPA EDF ..."), then its brand and what it sells.
/// </summary>
internal static partial class FrenchLabels
{
    /// <summary>The brand named, or else (null) the category its words give; Fuel: the pump of a shop, not the shop.</summary>
    public sealed record Reading(BrandEntry? Brand, string? Category, bool Fuel);

    /// <summary>Terminals cut the names of shops: from this length on, the last word may be the beginning of one.</summary>
    private const int CutLength = 14;

    /// <summary>How many words of a town may come before the shop ("PAIEMENT CB 0411 LYON 03 FNAC").</summary>
    private const int TownWords = 4;

    private sealed record Pattern(string Text, bool First, bool RunsIn, BrandEntry Entry);
    private sealed record Word(string Text, bool First, string Category);

    private static readonly Pattern[] Patterns =
    [
        .. FrenchBrands.All.SelectMany(e => e.Patterns.Select(p => ToPattern(p, e))),
        // The same brand is written here with its French patterns.
        .. BuiltInBrands.All.Where(e => !FrenchBrands.NotInFrance.Contains(e.Brand) && FrenchBrands.All.All(f => f.Brand != e.Brand)).SelectMany(e => e.Patterns.Select(p => ToPattern(p, e))),
    ];

    private static readonly Word[] Words =
        [.. FrenchBrands.ShopWords.SelectMany(g => g.Words.Select(w => new Word(Classifier.Normalize(w.TrimStart('^')), w[0] == '^', g.Category)))];

    private static readonly string[] Fuel = [.. FrenchBrands.FuelWords.Select(w => " " + w + " ")];

    /// <summary>The words that start like a brand and are not it, when a bank prints names run together.</summary>
    private static readonly string[] NotRunIn = ["ESSONNE", "MONOPOLE", "MONOPOLY", "CARREFOURS"];

    /// <summary>Who took the payment for the shop: "SC-REST HANOI", "SUMUP *BOULANGERIE".</summary>
    private static readonly HashSet<string> Collectors = ["SC", "SP", "SQ", "IZ", "PPG", "SUMUP", "ZETTLE", "IZETTLE", "NYA", "WLP", "HPY"];

    private static readonly HashSet<string> LegalForms = ["SAS", "SASU", "SARL", "EURL", "SNC", "SCI", "SCM", "SELARL", "SELAS", "STE", "SOCIETE", "ETS", "ETABLISSEMENTS", "MR", "MME"];

    private static readonly HashSet<string> Articles = ["LE", "LA", "LES", "L", "AU", "AUX", "A"];

    /// <summary>What a bank writes before the name of who is paid or pays.</summary>
    private static readonly HashSet<string> BankWords =
    [
        "PRLV", "PRELEVEMENT", "PRELEVEMENTS", "SEPA", "EUROPEEN", "VIR", "VIRT", "VIREMENT", "INST", "INSTANTANE", "RECU", "EMIS", "DE", "TIP", "REJ", "REJET",
        "CHEQUE", "CHQ", "ECH", "ECHEANCE", "COTIS", "COTISATION", "FRAIS", "RETRAIT", "RET", "REM", "REMISE", "INTERETS", "INTERET", "AGIOS", "COMMISSION", "COMMISSIONS",
        "ABONNEMENT", "REMB", "REMBOURSEMENT", "ACHAT", "VENTE", "DEPOT", "VERSEMENT", "ANNUL", "ANNULATION", "DAB", "GAB", "PRET",
    ];

    private static readonly ConcurrentDictionary<string, BrandEntry> FuelBrands = new(StringComparer.Ordinal);

    private static Pattern ToPattern(string pattern, BrandEntry entry) =>
        new(Classifier.Normalize(pattern.Trim('^', '*')), pattern[0] == '^', pattern[^1] == '*', entry);

    /// <summary>The words some banks print without a space between them: "PRLVSEPA", "CARTE17/10/25GARDAIRROMAIN".</summary>
    public static string Unglue(string normalized) =>
        GluedDate().Replace(GluedTransfer().Replace(normalized, "$1 $2"), "$1 $2 ");

    /// <summary>A purchase settled at once or with the month's others, not the month's debit: "FACTURE CARTE DU 030925 SHOP".</summary>
    public static bool IsPurchase(string normalized) => PurchaseLabel().Match(normalized) is { Success: true } m && !MonthsDebit().IsMatch(m.Groups["shop"].Value);

    public static Reading Read(string normalized)
    {
        var label = Unglue(normalized);
        var card = PurchaseLabel().Match(label);
        var name = card.Success ? Shop(card.Groups["shop"].Value) : label;
        var words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        // A shop's name by itself, as exports with a column for it give it, is read like the one of a card purchase.
        var shop = card.Success || words.Count > 0 && !BankWords.Contains(words[0]) && !words[0].All(char.IsDigit);
        if (!card.Success)
            while (words.Count > 1 && (BankWords.Contains(words[0]) || words[0].All(char.IsDigit))) words.RemoveAt(0);
        while (words.Count > 1 && (Collectors.Contains(words[0]) || LegalForms.Contains(words[0]))) words.RemoveAt(0);
        if (words is ["S", "A", "S", _, ..]) words.RemoveRange(0, 3);
        if (words.Count == 0) return new Reading(null, null, false);

        var text = string.Join(' ', words);
        var padded = " " + text + " ";
        var firsts = Firsts(words, card.Success && card.Groups["town"].Success ? TownWords : 0);
        var (brand, at) = BrandIn(padded, firsts);
        if ((shop || label.StartsWith("PRLV ", StringComparison.Ordinal) || label.StartsWith("PRELEVEMENT ", StringComparison.Ordinal)) && ShopAt(text, words, firsts) is { } chain && (brand is null || chain.At < at || chain.At == at && chain.Length > LengthAt(padded, at, brand)))
            (brand, at) = (chain.Entry, chain.At);
        if (!shop) return new Reading(brand, null, false);
        // A name cut inside a longer one: "GALERIES LAFAYE", "CARREFOUR BANQU" (the lender, not the shop).
        if (text.Length >= CutLength && Patterns.Where(p => p.Text.Length > text.Length && p.Text[text.Length] != ' ' && p.Text.StartsWith(text, StringComparison.Ordinal))
                .Select(p => p.Entry).Distinct().Take(2).ToList() is [var whole]) (brand, at) = (whole, 0);
        if (brand is { CategoryId: "groceries" } && IsFuel(words, padded))
            return new Reading(FuelBrands.GetOrAdd(brand.Brand, b => new BrandEntry(b + " Fuel", "car")), "car", true);

        var category = CategoryOf(padded, firsts);
        // "RESTAURANT LE PRINTEMPS" is a restaurant: the word that starts the name says more than a brand further on.
        if (brand is not null && at > 0 && category?.Leads == true && category.Value.Category != brand.CategoryId) brand = null;
        return new Reading(brand, category?.Category ?? CutCategory(text), false);
    }

    /// <summary>The name of the shop without the date, the card and the numbers printed after it.</summary>
    private static string Shop(string rest) => LoneDigits().Replace(AfterShop().Replace(rest, ""), "").Trim();

    /// <summary>Where the name can start: at the first word, or after a town the bank writes first.</summary>
    private static List<int> Firsts(List<string> words, int town)
    {
        var starts = new List<int>();
        for (int i = 0, at = 0; i < words.Count && i <= town; at += words[i].Length + 1, i++) starts.Add(at);
        return starts;
    }

    /// <summary>The brand named first; at the same place, the longest one ("UBER EATS" over "UBER").</summary>
    private static (BrandEntry? Brand, int At) BrandIn(string padded, List<int> firsts)
    {
        BrandEntry? best = null;
        var bestAt = int.MaxValue;
        var bestLength = 0;
        foreach (var p in Patterns)
        {
            var at = Find(padded, p.Text, p.First, p.RunsIn, firsts);
            if (at < 0 || at > bestAt || at == bestAt && p.Text.Length <= bestLength) continue;
            (best, bestAt, bestLength) = (p.Entry, at, p.Text.Length);
        }
        return (best, bestAt);
    }

    private static int Find(string padded, string text, bool first, bool runsIn, List<int> firsts)
    {
        // Run into the next word: only where the name starts, and never a longer word of its own.
        if (runsIn || first)
        {
            foreach (var at in firsts)
            {
                if (string.CompareOrdinal(padded, at + 1, text, 0, text.Length) != 0) continue;
                if (padded[at + 1 + text.Length] == ' ') return at;
                if (runsIn && !NotRunIn.Any(w => string.CompareOrdinal(padded, at + 1, w, 0, w.Length) == 0)) return at;
            }
            if (first) return -1;
        }
        return padded.IndexOf(" " + text + " ", StringComparison.Ordinal);
    }

    private static int LengthAt(string padded, int at, BrandEntry brand) =>
        Patterns.Where(p => ReferenceEquals(p.Entry, brand) && string.CompareOrdinal(padded, at + 1, p.Text, 0, p.Text.Length) == 0).Select(p => p.Text.Length).DefaultIfEmpty(0).Max();

    /// <summary>A chain of the list whose name starts the shop's, whole or cut by the terminal.</summary>
    private static (BrandEntry Entry, int At, int Length)? ShopAt(string text, List<string> words, List<int> firsts)
    {
        for (var i = 0; i < firsts.Count; i++)
        {
            var rest = text[firsts[i]..];
            if (FrenchShops.Starting(words[i], rest) is { } found) return (found.Entry, firsts[i], found.Length);
        }
        return text.Length >= CutLength && FrenchShops.Cut(text) is { } cut ? (cut, 0, text.Length) : null;
    }

    /// <summary>What the words of the name sell; Leads: the name starts with that word (after "LE", "LA"...).</summary>
    private static (string Category, bool Leads)? CategoryOf(string padded, List<int> firsts)
    {
        var start = 0;
        while (Articles.Contains(padded[(start + 1)..padded.IndexOf(' ', start + 1)]) && padded.IndexOf(' ', start + 1) < padded.Length - 1) start = padded.IndexOf(' ', start + 1);
        List<int> starts = [.. firsts, start];
        foreach (var w in Words)
            if (starts.Contains(padded.IndexOf(" " + w.Text + " ", StringComparison.Ordinal))) return (w.Category, true);
        foreach (var w in Words)
            if (!w.First && padded.Contains(" " + w.Text + " ", StringComparison.Ordinal)) return (w.Category, false);
        return null;
    }

    /// <summary>The end of a name the terminal cut inside a word ("EXEMPLE BOULANG", "CLINIQUE VETERI"), when only one kind of shop fits.</summary>
    private static string? CutCategory(string text)
    {
        if (text.Length < CutLength) return null;
        for (var at = 0; at >= 0; at = text.IndexOf(' ', at) + 1 is var next and > 0 ? next : -1)
        {
            var end = text[at..];
            if (end.Length < 4) break;
            var kinds = Words.Where(w => !w.First && w.Text.Length > end.Length && w.Text[end.Length] != ' ' && w.Text.StartsWith(end, StringComparison.Ordinal))
                .Select(w => w.Category).Distinct().ToList();
            if (kinds.Count == 1) return kinds[0];
        }
        return null;
    }

    private static bool IsFuel(List<string> words, string padded) =>
        Fuel.Any(w => padded.Contains(w, StringComparison.Ordinal))
        || padded.Length >= CutLength + 2 && words[^1].Length >= 4 && Fuel.Any(w => w.StartsWith(" " + words[^1], StringComparison.Ordinal))
        || words[0].Length > 6 && (words[0].EndsWith("DAC", StringComparison.Ordinal) || words[0].EndsWith("CARBURANT", StringComparison.Ordinal) || words[0].EndsWith("STATION", StringComparison.Ordinal));

    /// <summary>The key of a correction is about the pump too: one made for the shop does not apply to it.</summary>
    public static bool NamesFuel(string key) => IsFuel([.. key.Split(' ')], " " + key + " ");

    [GeneratedRegex(@"^(?:\d+ ?)?(PRLV|VIR)(SEPA|INST|VIREMENT)(?= |[A-Z])")]
    private static partial Regex GluedTransfer();

    [GeneratedRegex(@"(?: \d)+$")]
    private static partial Regex LoneDigits();

    [GeneratedRegex(@"\b(CARTE|AVOIR) ?(\d\d \d\d(?: \d\d)?) ?(?=[A-Z])")]
    private static partial Regex GluedDate();

    // What stands where the shop would, in the debit of the month: "CARTE X1234 DEBIT DIFFERE", "CB DEBIT DIFFERE".
    [GeneratedRegex(@"^(?:X?\d{4} )?(?:DEBIT )?DIFFERE\b")]
    private static partial Regex MonthsDebit();

    // "CB SHOP FACT 300925" · "CARTE 06/12/24 SHOP" · "CARTE X1234 05/12 SHOP" · "FACTURE CARTE DU 030925 SHOP" · "PAIEMENT CB 0411 TOWN SHOP".
    [GeneratedRegex(@"^(?:(?:ACHAT|PAIEMENT|FACTURE|AVOIR|ANNUL|ANNULATION|CREDIT|REMBOURSEMENT|DEBIT|PAR) )*(?:(?:CB|CARTE|PSC)(?: BANCAIRE)?(?: DU(?= \d)|(?! DU \d))|AVOIR(?= \d\d \d\d))(?: X?\d{4}(?= \d\d \d\d))?(?: \d\d \d\d(?: \d\d(?:\d\d)?)?| \d{6}|(?<town> \d{4}))?(?: SANS CONTACT)? (?=\S*[A-Z])(?<shop>.+)$")]
    private static partial Regex PurchaseLabel();

    [GeneratedRegex(@"(?: FACT \d{6}.*| CARTE (?:NO |NUMERO |N )?X*\d.*| ?CB \d{4}\b.*| \d\d \d\d \d\d(?: .*)?)$")]
    private static partial Regex AfterShop();
}

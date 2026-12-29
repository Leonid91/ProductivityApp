using System.Globalization;
using ProductivityApp.Finance.Classification;
using ProductivityApp.Finance.Model;

namespace ProductivityApp.Finance.Services;

// ==================================================================================================== recurring

/// <summary>
/// Finds the payments and income that come back regularly (rent, insurance, phone, subscriptions, salary...),
/// over the whole history, so each period can show them apart with their total.
/// </summary>
public static class RecurringDetector
{
    /// <summary>Recurring by nature: one payment in these categories is enough.</summary>
    public static readonly HashSet<string> BillCategories = ["housing", "utilities", "telecom", "subscriptions", "insurance", "salary"];

    /// <summary>
    /// Bought again and again at the same price without being a commitment (a coffee, a bus fare, the same take-away):
    /// never recurring, whatever the amounts.
    /// </summary>
    public static readonly HashSet<string> EverydayCategories = ["groceries", "restaurants", "transport", "car", "cash", "travel", "gifts", "refunds",
        // The month's debit of a card: whatever was bought with it, two months of near amounts are a coincidence.
        Categories.CardSpending];

    /// <summary>
    /// Returns, for every recurring operation, how often it comes back ("monthly", "twice a month", "yearly").
    /// Operations are grouped by brand and direction, then by amount (two phone lines at the same operator are two
    /// series). A series is recurring when it shows up in at least two different months at a steady amount, at most
    /// a few times a month.
    /// </summary>
    public static Dictionary<long, string> Detect(IReadOnlyList<Transaction> all)
    {
        var result = new Dictionary<long, string>();
        var counted = all.Where(t => Categories.Get(t.CategoryId).Kind != CategoryKind.Transfer).ToList();

        // A bill category is enough on its own, except for a known shop the bank filed under a bill heading
        // (an Amazon purchase under "Internet"): that one must come back like anything else.
        var shops = BuiltInBrands.All.Where(b => !BillCategories.Contains(b.CategoryId)).Select(b => b.Brand).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var t in counted.Where(t => BillCategories.Contains(t.CategoryId) && !shops.Contains(t.Brand)))
            result[t.Id] = "monthly";

        foreach (var group in counted.GroupBy(t => (Brand: t.Brand.Trim().ToUpperInvariant(), In: t.Amount > 0)))
        {
            var income = group.Key.In;
            var tolerance = income ? 1.4m : 1.25m;
            foreach (var series in Clusters(group.ToList(), tolerance))
            {
                var months = series.GroupBy(t => t.Date.Year * 12 + t.Date.Month).ToList();
                if (months.Count < 2) continue;
                var perMonth = (double)series.Count / months.Count;
                var category = series.GroupBy(t => t.CategoryId).OrderByDescending(g => g.Count()).First().Key;
                if (EverydayCategories.Contains(category)) continue;
                var bill = (BillCategories.Contains(category) && !shops.Contains(series[0].Brand)) || income;
                // Something else (a hairdresser, an online shop) must come back exactly once a month at a near-equal price.
                if (!bill && (months.Any(m => m.Count() != 1) || Spread(series) > 1.06m)) continue;
                if (perMonth > 2.5) continue;
                // A deferred debit card pays for everything bought in a year: two purchases at one price are a coincidence, three
                // months in a row are not.
                if (!bill && series.Any(t => t.Deferred) && (months.Count < 3 || months.Max(m => m.Key) - months.Min(m => m.Key) != months.Count - 1)) continue;
                var span = months.Max(m => m.Key) - months.Min(m => m.Key);
                string frequency;
                if (span >= 11 * (months.Count - 1))
                {
                    // Months far apart: yearly only when each comes about a year after the one before (11 to 13 months).
                    // The same amount met again at another time (a gift of 50 in April 2023, again in April 2024, then
                    // in August 2026) is a coincidence, not a payment that comes back.
                    var keys = months.Select(m => m.Key).Order().ToList();
                    if (!keys.Zip(keys.Skip(1), (a, b) => b - a).All(gap => gap is >= 11 and <= 13)) continue;
                    frequency = "yearly";
                }
                else frequency = perMonth >= 1.8 ? "twice a month" : "monthly";
                foreach (var t in series) result[t.Id] = frequency;
            }
        }
        return result;
    }

    private static decimal Spread(List<Transaction> s)
    {
        var a = s.Select(t => Math.Abs(t.Amount)).ToList();
        return a.Min() == 0 ? decimal.MaxValue : a.Max() / a.Min();
    }

    /// <summary>Splits operations into series of similar amounts (each within <paramref name="tolerance"/> times the smallest).</summary>
    private static IEnumerable<List<Transaction>> Clusters(List<Transaction> items, decimal tolerance)
    {
        var sorted = items.OrderBy(t => Math.Abs(t.Amount)).ToList();
        var current = new List<Transaction>();
        foreach (var t in sorted)
        {
            if (current.Count > 0 && Math.Abs(t.Amount) > Math.Abs(current[0].Amount) * tolerance)
            {
                yield return current;
                current = [];
            }
            current.Add(t);
        }
        if (current.Count > 0) yield return current;
    }
}

// ==================================================================================================== movements

/// <summary>
/// One movement of money, seen once: from an account (or the outside) to another account (or the outside).
/// FromType / ToType name the type of an own account ("Chequing account"), FromBank / ToBank its bank; null for the
/// outside. FromAccount / ToAccount are the own accounts (two accounts of two banks can have the same name).
/// Between two currencies (an international transfer): what was sent and what was received, each in its own currency,
/// and <see cref="Lost"/>, what the banks kept (their rate and fees) in the currency of the period: the amount sent at
/// the rate of its day, less the amount received.
/// </summary>
public sealed record MovementView(
    string Date, string CategoryId, string Label, decimal Amount, string From, string To, bool FromOutside, bool ToOutside,
    long EditId, long? OtherId, string? FromType = null, string? ToType = null, long? FromAccount = null, long? ToAccount = null,
    string? FromBank = null, string? ToBank = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] decimal? Sent = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? SentCurrency = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] decimal? Received = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? ReceivedCurrency = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] decimal? Lost = null);

/// <summary>The total moved from one place to another over a period.</summary>
public sealed record Flow(string From, string To, decimal Amount, bool FromOutside, bool ToOutside, int Count);

public static class Movements
{
    public const string Outside = "Outside (not imported)";
    public const string OutsideInvestments = "Investments (not imported)";
    public const string OutsideBank = "Bank account (not imported)";
    public const string OutsideCard = "Credit card (not imported)";

    /// <summary>Names the classifier gives to bank movements that do not say who is on the other side.</summary>
    private static readonly HashSet<string> GenericBrands = new(StringComparer.OrdinalIgnoreCase)
    {
        "Interac e-Transfer", "Transfer between accounts", "Credit card payment", "Bill payment", "Unknown", "Bank fees",
    };

    /// <summary>
    /// Every transfer, card payment and investment of the period, each movement once. Its two halves (when both accounts
    /// are imported) make one line; a half alone goes to or comes from the outside: an account that is not imported,
    /// another person, an investment account.
    /// </summary>
    /// <summary>Accounts at no bank of the list (cash, manual entries) are shown together under this name.</summary>
    public const string OtherAccounts = "Other accounts";

    /// <param name="bankNames">The names of the person's banks: each account is drawn inside the box of its bank.</param>
    public static List<MovementView> Build(IReadOnlyList<Transaction> period, IReadOnlyDictionary<long, Transaction> linked, IReadOnlyDictionary<long, Account> accounts,
        IReadOnlyDictionary<long, string>? bankNames = null)
    {
        string? Type(long? id) => id is { } x && accounts.TryGetValue(x, out var a) ? AccountTypes.Label(a.Kind, a.System) : null;
        string? Bank(long? id) => id is { } x && accounts.TryGetValue(x, out var a)
            ? a.BankId is { } b && bankNames?.GetValueOrDefault(b) is { Length: > 0 } n ? n : OtherAccounts
            : null;
        var raw = BuildRaw(period, linked, accounts);
        return raw.Select(m => m with { FromType = Type(m.FromAccount), ToType = Type(m.ToAccount), FromBank = Bank(m.FromAccount), ToBank = Bank(m.ToAccount) }).ToList();
    }

    private static List<MovementView> BuildRaw(IReadOnlyList<Transaction> period, IReadOnlyDictionary<long, Transaction> linked, IReadOnlyDictionary<long, Account> accounts)
    {
        var list = new List<MovementView>();
        var seen = new HashSet<long>();
        // The period's own operations (converted to the display currency in a report of every bank).
        var inPeriod = period.ToDictionary(t => t.Id);
        var cards = accounts.Values.Where(a => a.Kind == AccountKind.CreditCard).ToList();
        string Name(long id) => accounts.TryGetValue(id, out var a) ? a.Name : "Account";
        foreach (var t in period.Where(t => Categories.IsTransfer(t.CategoryId)).OrderBy(t => t.Date).ThenBy(t => t.Id))
        {
            if (!seen.Add(t.Id)) continue;
            var other = t.LinkedId is { } lid && linked.TryGetValue(lid, out var o) ? o : null;
            if (other is not null)
            {
                seen.Add(other.Id);
                var (out_, in_) = t.Amount < 0 ? (t, other) : (other, t);
                // The amount sent, as the period shows it; the amount received when the sending half is out of the
                // period (in two currencies the two differ by the banks' rate and fees).
                var amount = Math.Abs(inPeriod.TryGetValue(out_.Id, out var sent) ? sent.Amount : t.Amount);
                // As the banks wrote them (the period's may be converted): two currencies, an international transfer.
                var (so, si) = (linked.GetValueOrDefault(out_.Id) ?? out_, linked.GetValueOrDefault(in_.Id) ?? in_);
                var across = so.Currency != si.Currency;
                // The half to edit: one the period shows (each bank's part shows its own), the bank's line before one made by the app.
                var edit = new[] { out_, in_ }.OrderBy(x => inPeriod.ContainsKey(x.Id) ? 0 : 1).ThenBy(x => x.MadeFor is null ? 0 : 1).First();
                list.Add(new MovementView(Iso(out_.Date), out_.CategoryId, out_.Brand, amount, Name(out_.AccountId), Name(in_.AccountId),
                    false, false, edit.Id, edit == out_ ? in_.Id : out_.Id, FromAccount: out_.AccountId, ToAccount: in_.AccountId,
                    Sent: across ? -so.Amount : null, SentCurrency: across ? so.Currency : null,
                    Received: across ? si.Amount : null, ReceivedCurrency: across ? si.Currency : null));
                continue;
            }
            var kind = accounts.TryGetValue(t.AccountId, out var acc) ? acc.Kind : AccountKind.Bank;
            string counterpart;
            var counterpartOutside = true;
            long? counterpartId = null;
            if (t.OtherAccount is { } chosen && chosen != Transaction.OutsideApp && accounts.ContainsKey(chosen))
                (counterpart, counterpartOutside, counterpartId) = (Name(chosen), false, chosen);
            else if (t.OtherAccount is null && t.CategoryId == Categories.CardPayments && kind != AccountKind.CreditCard && t.Amount < 0)
            {
                // A card paid from this account: the card is the person's own even when its other half is not imported.
                if (cards.Count == 1) { counterpart = cards[0].Name; counterpartOutside = false; counterpartId = cards[0].Id; }
                else counterpart = OutsideCard;
            }
            else if (kind == AccountKind.CreditCard && t.Amount > 0) counterpart = OutsideBank;
            else if (t.CategoryId == Categories.Investments) counterpart = OutsideInvestments;
            // A transfer that names someone (Interac from or to a person, another bank) says who is on the other side.
            else if (!GenericBrands.Contains(t.Brand)) counterpart = $"{t.Brand} (not imported)";
            else counterpart = Outside;
            list.Add(t.Amount < 0
                ? new MovementView(Iso(t.Date), t.CategoryId, t.Brand, -t.Amount, Name(t.AccountId), counterpart, false, counterpartOutside, t.Id, null,
                    FromAccount: t.AccountId, ToAccount: counterpartId)
                : new MovementView(Iso(t.Date), t.CategoryId, t.Brand, t.Amount, counterpart, Name(t.AccountId), counterpartOutside, false, t.Id, null,
                    FromAccount: counterpartId, ToAccount: t.AccountId));
        }
        return list;
    }

    /// <summary>
    /// The operations without the arrivals whose departure is listed too: a list of operations shows a transfer once, as
    /// the money that left.
    /// </summary>
    public static List<TransactionView> Once(IReadOnlyList<TransactionView> operations)
    {
        var left = operations.Where(t => t.Amount < 0 && t.LinkedId is not null).Select(t => t.Id).ToHashSet();
        return [.. operations.Where(t => !(t.Amount > 0 && t.LinkedId is { } other && left.Contains(other)))];
    }

    public static List<Flow> Flows(IEnumerable<MovementView> movements) => movements
        .GroupBy(m => (m.FromAccount, m.ToAccount, m.From, m.To, m.FromOutside, m.ToOutside))
        .Select(g => new Flow(g.Key.From, g.Key.To, g.Sum(m => m.Amount), g.Key.FromOutside, g.Key.ToOutside, g.Count()))
        .OrderByDescending(f => f.Amount)
        .ToList();

    private static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

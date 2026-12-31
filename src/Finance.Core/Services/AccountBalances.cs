using ProductivityApp.Finance.Model;

namespace ProductivityApp.Finance.Services;

/// <summary>
/// The balance of every account at the end of any day, worked out from the balances its statements give or the person typed, and
/// its operations.
/// </summary>
/// <remarks>
/// A balance starts from the nearest one known before the day (a closing balance on its day, an opening balance on the day
/// before its statement), then adds the operations up to the day; before the first one known, the operations in between are
/// taken off it. One typed by hand comes before those of the statements on its day. Without any (a card's export often gives none) the account is counted from zero before its first operation:
/// see <see cref="Known"/>.
/// </remarks>
public sealed class AccountBalances
{
    /// <summary>A balance a statement gives (none: typed by hand), at the end of a day, as money held (what is owed on a card is negative).</summary>
    private sealed record Anchor(DateOnly Day, decimal Value, bool Closing, StatementRecord? Statement);

    private sealed record Entry(Account Account, DateOnly First, DateOnly Last, List<Anchor> Anchors, DateOnly[] Days, decimal[] Sums);

    /// <summary>A card payment one side shows, and the accounts whose data stops before they can show the other half.</summary>
    public sealed record Payment(Transaction Operation, bool Card, IReadOnlyList<long> Others);

    private readonly Dictionary<long, Entry> _entries = [];

    /// <summary>The accounts with data, in the order given.</summary>
    public IReadOnlyList<Account> Accounts { get; }

    /// <summary>The card payments seen on one side only, in the order of the operations.</summary>
    public IReadOnlyList<Payment> LoosePayments { get; }

    public AccountBalances(IReadOnlyList<Account> accounts, IReadOnlyList<StatementRecord> statements, IReadOnlyList<Transaction> operations,
        IReadOnlyList<TypedCash>? typed = null)
    {
        // A deferred purchase takes nothing from the account: the card's debit of the month does.
        var byAccount = operations.Where(t => !t.Deferred).GroupBy(t => t.AccountId).ToDictionary(g => g.Key, g => g.ToList());
        var statementsOf = statements.GroupBy(s => s.AccountId).ToDictionary(g => g.Key, g => g.ToList());
        foreach (var a in accounts)
        {
            var ops = byAccount.GetValueOrDefault(a.Id) ?? [];
            var mine = statementsOf.GetValueOrDefault(a.Id) ?? [];
            // The days an account has data for are those of its own lines: a half made by the app says nothing of the others.
            // (An account kept by hand has no other data: every operation counts.)
            var own = ops.Where(t => t.MadeFor is null).ToList();
            var days = (mine.Count > 0 && own.Count > 0 ? own : ops).Select(t => t.BookedDay)
                .Concat(mine.SelectMany(s => new[] { s.PeriodStart, s.PeriodEnd }).OfType<DateOnly>()).ToList();
            if (days.Count == 0) continue;
            // A statement's closing balance holds every line of it, even one the bank books after its last day.
            var closed = mine.Where(s => s.ClosingBalance is not null && s.PeriodEnd is not null).ToDictionary(s => s.Id, s => s.PeriodEnd!.Value);
            DateOnly DayOf(Transaction t) => t.StatementId is { } s && closed.TryGetValue(s, out var end) && end < t.BookedDay ? end : t.BookedDay;
            var byDay = ops.GroupBy(DayOf).OrderBy(g => g.Key).ToList();
            var sums = new decimal[byDay.Count];
            for (var i = 0; i < sums.Length; i++) sums[i] = (i == 0 ? 0 : sums[i - 1]) + byDay[i].Sum(t => t.Amount);
            _entries[a.Id] = new Entry(a, days.Min(), days.Max(),
                [.. Anchors(a, mine, ops), .. (typed ?? []).Where(c => c.AccountId == a.Id).Select(c => new Anchor(c.HoldsTo, c.Amount, true, null))], [.. byDay.Select(g => g.Key)], sums);
        }
        Accounts = [.. accounts.Where(a => _entries.ContainsKey(a.Id))];

        var kinds = accounts.ToDictionary(a => a.Id, a => a.Kind);
        LoosePayments = [.. operations
            .Where(t => !t.Deferred && t.LinkedId is null && kinds.ContainsKey(t.AccountId)
                && (Categories.Root(t.CategoryId).Id == Categories.CardPayments || t.CategoryId == Categories.CardPayments))
            .Select(t => (Op: t, Card: kinds[t.AccountId] == AccountKind.CreditCard))
            .Where(p => p.Card ? p.Op.Amount > 0 : p.Op.Amount < 0)
            .Select(p => new Payment(p.Op, p.Card, [.. _entries
                .Where(e => p.Op.OtherAccount is null && e.Key != p.Op.AccountId && (kinds[e.Key] == AccountKind.CreditCard) != p.Card
                    && e.Value.Last < p.Op.Date.AddDays(TransferMatcher.Window))
                .Select(e => e.Key).Order()]))];
    }

    /// <summary>The first and the last day the account has data for.</summary>
    public (DateOnly First, DateOnly Last) Covered(long account) => (_entries[account].First, _entries[account].Last);

    /// <summary>Whether a balance of the account is known, from a statement or typed by hand; without one it is counted from zero.</summary>
    public bool Known(long account) => _entries[account].Anchors.Count > 0;

    /// <summary>
    /// The last day whose operations a balance typed now for the end of a day counts: that day once it is over, else today, or the
    /// last day the account has data for when that is later.
    /// </summary>
    public DateOnly HoldsTo(long account, DateOnly day, DateOnly today)
    {
        var e = _entries[account];
        var last = e.Anchors.Where(a => a.Statement is not null).Select(a => a.Day).Append(e.Last).Append(e.Days.Length > 0 ? e.Days[^1] : e.Last).Append(today).Max();
        return day < last ? day : last;
    }

    /// <summary>The day of the latest balance known (null when none is), and the statement it is from (none when typed by hand).</summary>
    public (DateOnly Day, StatementRecord? Statement)? Latest(long account) =>
        From(_entries[account], DateOnly.MaxValue) is { } x ? (x.Day, x.Statement) : null;

    /// <summary>The balance of the account at the end of a day, in its own currency.</summary>
    public decimal At(long account, DateOnly day)
    {
        var e = _entries[account];
        return From(e, day) is { } known ? known.Value + UpTo(e, day) - UpTo(e, known.Day) : UpTo(e, day);
    }

    /// <summary>
    /// The balance to start from: the latest on the day or before, else the first after it. When a statement ends the day
    /// another starts from, the first is the balance of that day and the second the one the days after it go on from (the
    /// monthly statement of a deferred debit card starts again from nothing).
    /// </summary>
    private static Anchor? From(Entry e, DateOnly day) =>
        e.Anchors.Where(a => a.Day <= day).OrderByDescending(a => a.Day).ThenByDescending(a => a.Statement is null).ThenByDescending(a => a.Closing == (a.Day == day)).FirstOrDefault()
        ?? e.Anchors.OrderBy(a => a.Day).ThenByDescending(a => a.Statement is null).ThenByDescending(a => a.Closing).FirstOrDefault();

    /// <summary>What the operations add up to at the end of a day.</summary>
    private static decimal UpTo(Entry e, DateOnly day)
    {
        var i = Array.BinarySearch(e.Days, day);
        if (i < 0) i = ~i - 1;
        return i < 0 ? 0 : e.Sums[i];
    }

    private static List<Anchor> Anchors(Account a, List<StatementRecord> mine, List<Transaction> ops)
    {
        var found = new List<Anchor>();
        foreach (var s in mine)
        {
            if (s.ClosingBalance is { } c && (s.ClosingDay ?? s.PeriodEnd) is { } end) found.Add(new Anchor(end, Held(a, s, c, ops), true, s));
            if (s.OpeningBalance is { } o && s.PeriodStart is { } start) found.Add(new Anchor(start.AddDays(-1), Held(a, s, o, ops), false, s));
        }
        return found;
    }

    /// <summary>
    /// A balance of a statement as money held. A card's PDF statement prints what is owed (a positive balance is a debt);
    /// a file export writes it signed like its operations. When both balances are known, the operations between them
    /// tell which one the statement does.
    /// </summary>
    private static decimal Held(Account a, StatementRecord s, decimal value, List<Transaction> ops)
    {
        if (a.Kind != AccountKind.CreditCard) return value;
        var moved = ops.Where(t => t.StatementId == s.Id).Sum(t => t.Amount);
        if (s.OpeningBalance is { } o && s.ClosingBalance is { } c && moved != 0 && (c - o == moved || c - o == -moved)) return c - o == moved ? value : -value;
        return s.Method.StartsWith("Layout", StringComparison.Ordinal) || s.Method.StartsWith("Template", StringComparison.Ordinal) ? -value : value;
    }
}

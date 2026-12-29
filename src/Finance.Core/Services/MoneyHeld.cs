using ProductivityApp.Finance.Model;

namespace ProductivityApp.Finance.Services;

/// <summary>
/// An account in the money the person holds: its balance on the last day its data covers (<see cref="AsOf"/>), in its
/// own currency, and converted to the display currency (null when no exchange rate is known). A credit card holds a
/// negative amount while money is owed on it. FromStatement: the balance starts from one a statement printed (or its
/// running balance), instead of from zero before the account's first operation.
/// </summary>
public sealed record HeldAccount(long Id, string Name, AccountKind Kind, string Currency, decimal Balance, DateOnly AsOf, decimal? Converted, bool FromStatement);

/// <summary>What keeps the money held from being exact (see <see cref="MoneyHeld"/>).</summary>
public enum HeldIssueKind
{
    /// <summary>No statement gives the account's balance: it is counted from zero before its first operation.</summary>
    OpeningUnknown,
    /// <summary>The statement the balance starts from does not add up (its balances and operations disagree).</summary>
    NotVerified,
    /// <summary>No statement covers some weeks after the balance the account starts from: operations of those days may be missing.</summary>
    Gap,
    /// <summary>No exchange rate converts the account's currency to the display currency: it is left out of the total.</summary>
    NoRate,
    /// <summary>
    /// A card payment one side shows and the other cannot show yet, the other account's data stopping before it: the
    /// money is counted as already moved.
    /// </summary>
    InTransit,
    /// <summary>A card received payments from an account that is not imported: that account's balance is not in the total.</summary>
    AccountNotImported,
    /// <summary>A card was paid that is not imported (or not that payment): that card's balance is not in the total.</summary>
    CardNotImported,
    /// <summary>Money put into savings or investments that are not imported: their value today is not in the total.</summary>
    HeldElsewhere,
}

/// <summary>
/// One thing that keeps the total from being exact. AccountId: the account concerned (null for a place money went to). Name: the account, or the brand the money went to (held elsewhere).
/// Amount: in the display currency (the money moved, sent or counted as moved; 0 when it does not apply). From and To:
/// the days concerned (the gap, the operations, the account's first day). Others: the accounts that may hold the other
/// half of a payment in transit.
/// </summary>
public sealed record HeldIssue(HeldIssueKind Kind, long? AccountId, string Name, decimal Amount, DateOnly? From, DateOnly? To, int Operations, IReadOnlyList<long> Others);

/// <summary>
/// The money the person holds, in the display currency, its accounts, and what keeps it from being exact. InTransit: the
/// card payments counted as moved already (added to the accounts, it makes the total).
/// </summary>
public sealed record MoneyHeldReport(string Currency, decimal Total, decimal InTransit, IReadOnlyList<HeldAccount> Accounts, IReadOnlyList<HeldIssue> Issues);

/// <summary>
/// The money the person holds now: the balance of every imported account on the last day its data covers, converted to
/// the display currency at the latest rate, cards counting what is owed on them as negative.
/// </summary>
/// <remarks>
/// <para>An account's balance starts from the latest balance one of its statements gives (closing balance, or opening
/// balance, or the running balance of an export), then adds the operations after it. A card's balance printed on a PDF
/// statement is what is owed (positive); in a file export it is signed like the operations: both are read.</para>
/// <para>Money that moves between the person's own accounts changes nothing. Money that leaves them for good (a
/// purchase, a bill, a transfer to someone) is spent: nothing is missing. What is reported:</para>
/// <list type="bullet">
/// <item>money put into savings or investments (category "Savings &amp; investments") with no other half in an imported
/// account: it is still the person's, its value today unknown (<see cref="HeldIssueKind.HeldElsewhere"/>), net of what
/// came back from the same place; giving a brand or an operation another category takes it out, and this category puts
/// it in;</item>
/// <item>a card payment seen on one side only. When the account that could show the other half has data only up to a
/// few days after the payment (it was exported earlier), the money is counted as moved already
/// (<see cref="HeldIssueKind.InTransit"/>); otherwise the other account is not imported.</item>
/// </list>
/// </remarks>
public static class MoneyHeld
{
    /// <summary>Days without any statement, after the balance an account starts from, reported as a gap.</summary>
    public const int GapDays = 31;

    public static MoneyHeldReport Compute(IReadOnlyList<Account> accounts, IReadOnlyList<StatementRecord> statements, IReadOnlyList<Transaction> operations,
        string currency, DateOnly today, TransferMatcher.Converter convert)
    {
        // A deferred purchase takes nothing from the account: the card's debit of the month does.
        operations = [.. operations.Where(t => !t.Deferred)];
        var byAccount = operations.GroupBy(t => t.AccountId).ToDictionary(g => g.Key, g => g.OrderBy(t => t.BookedDay).ToList());
        var statementsOf = statements.GroupBy(s => s.AccountId).ToDictionary(g => g.Key, g => g.ToList());
        var held = new List<HeldAccount>();
        var issues = new List<HeldIssue>();
        var ends = new Dictionary<long, DateOnly>();

        foreach (var a in accounts)
        {
            var ops = byAccount.GetValueOrDefault(a.Id) ?? [];
            var mine = statementsOf.GetValueOrDefault(a.Id) ?? [];
            // The days an account has data for are those of its own lines: a half made by the app says nothing of the others.
            // (An account kept by hand has no other data: every operation counts.)
            var own = ops.Where(t => t.MadeFor is null).ToList();
            var days = (mine.Count > 0 && own.Count > 0 ? own : ops).Select(t => t.BookedDay)
                .Concat(mine.Where(s => s.PeriodStart is not null).Select(s => s.PeriodStart!.Value))
                .Concat(mine.Where(s => s.PeriodEnd is not null).Select(s => s.PeriodEnd!.Value)).ToList();
            if (days.Count == 0) continue;
            var (start, end) = (days.Min(), days.Max());
            ends[a.Id] = end;

            var anchor = Anchor(a, mine, ops);
            var balance = anchor is { } x ? x.Value + ops.Where(t => t.BookedDay > x.Day).Sum(t => t.Amount) : ops.Sum(t => t.Amount);
            var converted = convert(balance, a.Currency, currency, today) is { } c ? Math.Round(c, 2, MidpointRounding.AwayFromZero) : (decimal?)null;
            held.Add(new HeldAccount(a.Id, a.Name, a.Kind, a.Currency, balance, end, converted, anchor is not null));

            if (anchor is null) issues.Add(new HeldIssue(HeldIssueKind.OpeningUnknown, a.Id, a.Name, 0, start, null, 0, []));
            else if (!anchor.Value.Statement.Verified)
                issues.Add(new HeldIssue(HeldIssueKind.NotVerified, a.Id, a.Name, 0, anchor.Value.Statement.PeriodStart, anchor.Value.Statement.PeriodEnd, 0, []));
            foreach (var (from, to) in Gaps(mine, anchor?.Day ?? start, end))
                issues.Add(new HeldIssue(HeldIssueKind.Gap, a.Id, a.Name, 0, from, to, 0, []));
            if (converted is null) issues.Add(new HeldIssue(HeldIssueKind.NoRate, a.Id, a.Name, 0, null, null, 0, []));
        }

        var kinds = accounts.ToDictionary(a => a.Id, a => a.Kind);
        var names = accounts.ToDictionary(a => a.Id, a => a.Name);
        var loose = operations.Where(t => t.LinkedId is null && kinds.ContainsKey(t.AccountId) && Categories.IsTransfer(t.CategoryId)).ToList();
        var adjustment = 0m;

        // Card payments seen on one side only.
        var payments = loose.Where(t => Categories.Root(t.CategoryId).Id == Categories.CardPayments || t.CategoryId == Categories.CardPayments)
            .Select(t => (Op: t, Card: kinds[t.AccountId] == AccountKind.CreditCard))
            .Where(p => p.Card ? p.Op.Amount > 0 : p.Op.Amount < 0)
            .Select(p => (p.Op, p.Card, Others: ends.Keys
                .Where(id => p.Op.OtherAccount is null && id != p.Op.AccountId && (kinds[id] == AccountKind.CreditCard) != p.Card && ends[id] < p.Op.Date.AddDays(TransferMatcher.Window)).Order().ToList()))
            .ToList();
        foreach (var g in payments.GroupBy(p => (p.Op.AccountId, p.Card, Moving: p.Others.Count > 0)))
        {
            var amounts = g.Select(p => convert(Math.Abs(p.Op.Amount), p.Op.Currency, currency, p.Op.Date)).ToList();
            var amount = Math.Round(amounts.Sum(v => v ?? 0), 2, MidpointRounding.AwayFromZero);
            var kind = g.Key.Moving ? HeldIssueKind.InTransit : g.Key.Card ? HeldIssueKind.AccountNotImported : HeldIssueKind.CardNotImported;
            // Received by a card: the paying account will show it out; paid from an account: the card will show its debt smaller.
            if (g.Key.Moving) adjustment += g.Key.Card ? -amount : amount;
            issues.Add(new HeldIssue(kind, g.Key.AccountId, names[g.Key.AccountId], amount, g.Min(p => p.Op.Date), g.Max(p => p.Op.Date), g.Count(),
                [.. g.SelectMany(p => p.Others).Distinct().Order()]));
        }

        // Savings and investments outside the imported accounts: what was put in, net of what came back, by place.
        foreach (var g in loose.Where(t => Categories.Root(t.CategoryId).Id == Categories.Investments).GroupBy(t => t.Brand.Length > 0 ? t.Brand : t.RawLabel, StringComparer.OrdinalIgnoreCase))
        {
            var sent = Math.Round(-g.Sum(t => convert(t.Amount, t.Currency, currency, t.Date) ?? 0), 2, MidpointRounding.AwayFromZero);
            if (sent <= 0) continue;
            issues.Add(new HeldIssue(HeldIssueKind.HeldElsewhere, null, g.Key, sent, g.Min(t => t.Date), g.Max(t => t.Date), g.Count(), []));
        }

        var total = held.Sum(h => h.Converted ?? 0) + adjustment;
        return new MoneyHeldReport(currency, Math.Round(total, 2, MidpointRounding.AwayFromZero), adjustment, held,
            [.. issues.OrderBy(i => i.Kind).ThenByDescending(i => i.Amount).ThenBy(i => i.Name, StringComparer.Ordinal)]);
    }

    /// <summary>
    /// The latest balance the account's statements give: a closing balance on the last day of its statement, or an opening
    /// balance on the day before its first; null when none gives one.
    /// </summary>
    private static (DateOnly Day, decimal Value, StatementRecord Statement)? Anchor(Account a, List<StatementRecord> mine, List<Transaction> ops)
    {
        (DateOnly Day, decimal Value, StatementRecord Statement)? best = null;
        foreach (var s in mine)
        {
            if (s.ClosingBalance is { } c && s.PeriodEnd is { } e && (best is null || e > best.Value.Day)) best = (e, Held(a, s, c, ops), s);
            if (s.OpeningBalance is { } o && s.PeriodStart is { } st && (best is null || st.AddDays(-1) > best.Value.Day)) best = (st.AddDays(-1), Held(a, s, o, ops), s);
        }
        return best;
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

    /// <summary>Stretches longer than <see cref="GapDays"/> between from and to that no statement covers.</summary>
    private static IEnumerable<(DateOnly From, DateOnly To)> Gaps(List<StatementRecord> mine, DateOnly from, DateOnly to)
    {
        var covered = mine.Where(s => s.PeriodStart is not null && s.PeriodEnd is not null).Select(s => (From: s.PeriodStart!.Value, To: s.PeriodEnd!.Value))
            .OrderBy(s => s.From).ToList();
        if (covered.Count == 0) yield break;
        var reached = from;
        foreach (var (s, e) in covered)
        {
            if (s.DayNumber - reached.DayNumber - 1 > GapDays && s > from) yield return (reached.AddDays(1), s.AddDays(-1));
            if (e > reached) reached = e;
        }
        if (to.DayNumber - reached.DayNumber > GapDays) yield return (reached.AddDays(1), to);
    }
}

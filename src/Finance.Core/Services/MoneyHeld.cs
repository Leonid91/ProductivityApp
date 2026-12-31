using ProductivityApp.Finance.Model;

namespace ProductivityApp.Finance.Services;

/// <summary>
/// An account in the money the person holds: its balance on the last day its data covers (<see cref="AsOf"/>), in its
/// own currency, and converted to the display currency (null when no exchange rate is known). A credit card holds a
/// negative amount while money is owed on it. FromStatement: the balance starts from one a statement printed (or its
/// running balance) or the person typed, instead of from zero before the account's first operation.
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
/// balance, or the running balance of an export) or from one typed by hand, then adds the operations after it. A card's balance printed on a PDF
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
        string currency, DateOnly today, TransferMatcher.Converter convert, IReadOnlyList<TypedCash>? typed = null)
    {
        var balances = new AccountBalances(accounts, statements, operations, typed);
        // A deferred purchase takes nothing from the account: the card's debit of the month does.
        operations = [.. operations.Where(t => !t.Deferred)];
        var statementsOf = statements.GroupBy(s => s.AccountId).ToDictionary(g => g.Key, g => g.ToList());
        var held = new List<HeldAccount>();
        var issues = new List<HeldIssue>();

        foreach (var a in balances.Accounts)
        {
            var (start, end) = balances.Covered(a.Id);
            var latest = balances.Latest(a.Id);
            var balance = Math.Round(balances.At(a.Id, DateOnly.MaxValue), 2, MidpointRounding.AwayFromZero);
            var converted = convert(balance, a.Currency, currency, today) is { } c ? Math.Round(c, 2, MidpointRounding.AwayFromZero) : (decimal?)null;
            held.Add(new HeldAccount(a.Id, a.Name, a.Kind, a.Currency, balance, end, converted, latest is not null));

            if (latest is null) issues.Add(new HeldIssue(HeldIssueKind.OpeningUnknown, a.Id, a.Name, 0, start, null, 0, []));
            else if (latest.Value.Statement is { } statement && !AddsUp(statement, operations))
                issues.Add(new HeldIssue(HeldIssueKind.NotVerified, a.Id, a.Name, 0, statement.PeriodStart, statement.PeriodEnd, 0, []));
            foreach (var (from, to) in Gaps(statementsOf.GetValueOrDefault(a.Id) ?? [], latest?.Day ?? start, end))
                issues.Add(new HeldIssue(HeldIssueKind.Gap, a.Id, a.Name, 0, from, to, 0, []));
            if (converted is null) issues.Add(new HeldIssue(HeldIssueKind.NoRate, a.Id, a.Name, 0, null, null, 0, []));
        }

        var kinds = accounts.ToDictionary(a => a.Id, a => a.Kind);
        var names = accounts.ToDictionary(a => a.Id, a => a.Name);
        var loose = operations.Where(t => t.LinkedId is null && kinds.ContainsKey(t.AccountId) && Categories.IsTransfer(t.CategoryId)).ToList();
        var adjustment = 0m;

        // Card payments seen on one side only.
        var payments = balances.LoosePayments.Select(p => (Op: p.Operation, p.Card, p.Others)).ToList();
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
    /// Whether nothing contradicts the balances of a statement: checked when it was read, or its operations making the
    /// difference between them. With one balance only, or the balance of another day, there is nothing to check.
    /// </summary>
    private static bool AddsUp(StatementRecord s, IReadOnlyList<Transaction> operations)
    {
        if (s.Verified || s.OpeningBalance is not { } opening || s.ClosingBalance is not { } closing || s.ClosingDay is not null) return true;
        var moved = closing - opening;
        var mine = operations.Where(t => t.AccountId == s.AccountId).ToList();
        return Math.Abs(moved) == Math.Abs(mine.Where(t => t.StatementId == s.Id).Sum(t => t.Amount))
            || Math.Abs(moved) == Math.Abs(mine.Where(t => t.BookedDay >= s.PeriodStart && t.BookedDay <= s.PeriodEnd).Sum(t => t.Amount));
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

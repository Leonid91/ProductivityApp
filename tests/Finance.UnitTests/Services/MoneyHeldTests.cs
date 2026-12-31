using System.Globalization;
using ProductivityApp.Finance.Model;
using ProductivityApp.Finance.Services;

namespace ProductivityApp.Finance.UnitTests.Services;

/// <summary>The money the person holds now (top of the window), and what keeps it from being exact.</summary>
public sealed class MoneyHeldTests
{
    private static readonly DateOnly Today = Day("2026-12-02");

    /// <summary>Euros are worth 1.5 Canadian dollars; no other rate is known.</summary>
    private static readonly Dictionary<(string, string), decimal?> Rates = new()
    {
        [("CAD", "CAD")] = 1m, [("EUR", "EUR")] = 1m, [("EUR", "CAD")] = 1.5m, [("CAD", "EUR")] = 1m / 1.5m, [("GBP", "GBP")] = 1m,
    };

    private static decimal? Convert(decimal amount, string from, string to, DateOnly day) => amount * Rates.GetValueOrDefault((from, to));

    private static DateOnly Day(string day) => DateOnly.Parse(day, CultureInfo.InvariantCulture);

    private static Account Chequing(long id = 1, string currency = "CAD") => new() { Id = id, Name = "Chequing", Currency = currency, Kind = AccountKind.Bank };
    private static Account Savings(long id = 2) => new() { Id = id, Name = "Savings", Kind = AccountKind.Savings };
    private static Account Card(long id = 3) => new() { Id = id, Name = "Card", Kind = AccountKind.CreditCard };

    private static StatementRecord Statement(long id, long account, string start, string end, decimal? opening = null, decimal? closing = null,
        string method = "CSV", bool verified = true) =>
        new() { Id = id, AccountId = account, PeriodStart = Day(start), PeriodEnd = Day(end), OpeningBalance = opening, ClosingBalance = closing, Method = method, Verified = verified };

    private static Transaction Op(long id, long account, string day, decimal amount, string category = Categories.OtherExpense, long? statement = null,
        long? linked = null, string brand = "", string currency = "CAD") =>
        new() { Id = id, AccountId = account, StatementId = statement, Date = Day(day), Amount = amount, CategoryId = category, LinkedId = linked, Brand = brand, Currency = currency };

/// <summary>An issue without the accounts it names (compared on their own).</summary>
    private static (HeldIssueKind, long?, string, decimal, DateOnly?, DateOnly?, int) Fields(HeldIssue i) => (i.Kind, i.AccountId, i.Name, i.Amount, i.From, i.To, i.Operations);

    private static MoneyHeldReport Held(Account[] accounts, StatementRecord[] statements, Transaction[] operations, string currency = "CAD") =>
        MoneyHeld.Compute(accounts, statements, operations, currency, Today, Convert);

    // ------------------------------------------------------------------------------------------------ balances

    [Fact]
    public void Compute_PurchaseOfADeferredCard_IsHeldUntilItsDebit()
    {
        var purchase = Op(2, 1, "2026-04-02", -100m);
        purchase.Deferred = true;

        var held = Held([Chequing()], [Statement(1, 1, "2026-03-01", "2026-03-31", closing: 1000m)], [Op(1, 1, "2026-03-10", -40m, statement: 1), purchase, Op(3, 1, "2026-05-04", -30m)]);

        Assert.Equal(970m, held.Total);
    }

    [Fact]
    public void Compute_ClosingBalanceThenLaterOperations_StartsFromTheBalance()
    {
        var held = Held([Chequing()], [Statement(1, 1, "2026-03-01", "2026-03-31", closing: 1000m)],
            [Op(1, 1, "2026-03-10", -40m, statement: 1), Op(2, 1, "2026-04-02", -100m), Op(3, 1, "2026-04-03", 25.5m)]);

        Assert.Equal((925.5m, Day("2026-04-03"), true), (held.Total, held.Accounts[0].AsOf, held.Accounts[0].FromStatement));
    }

    [Fact]
    public void Compute_OpeningBalanceOnly_AddsEveryOperationFromIt() =>
        Assert.Equal(650m, Held([Chequing()], [Statement(1, 1, "2026-03-01", "2026-03-31", opening: 500m)],
            [Op(1, 1, "2026-03-02", 200m, statement: 1), Op(2, 1, "2026-03-20", -50m, statement: 1)]).Total);

    [Fact]
    public void Compute_ExportRunningBalance_IsExactWithoutIssue()
    {
        // An export with a running balance: opening 0 before the first line, closing after the last.
        var held = Held([Chequing()], [Statement(1, 1, "2021-05-03", "2026-10-30", opening: 0m, closing: 1874.55m)],
            [Op(1, 1, "2021-05-03", 2000m, statement: 1), Op(2, 1, "2026-10-30", -125.45m, statement: 1)]);

        Assert.Equal((1874.55m, 0), (held.Total, held.Issues.Count));
    }

    public static TheoryData<string, string, decimal?, decimal, decimal> CardBalances => new()
    {
        // A PDF statement prints what is owed; a file export signs it like its operations.
        { "pdf-owed", "Layout", null, 300m, -300m },
        { "template-owed", "Template: Example Bank", null, 300m, -300m },
        { "export-signed", "CSV", null, -300m, -300m },
        { "ofx-signed", "OFX", null, -300m, -300m },
        // Both balances known: a purchase of 150 took them from 100 to 250 owed, whatever the method says.
        { "both-owed", "CSV", 100m, 250m, -250m },
        { "both-signed", "Layout", -100m, -250m, -250m },
    };

    [Theory]
    [MemberData(nameof(CardBalances))]
    public void Compute_CardBalance_CountsWhatIsOwedAsNegative(string method, string methodName, decimal? opening, decimal closing, decimal expected)
    {
        var held = Held([Card()], [Statement(1, 3, "2026-10-01", "2026-10-31", opening, closing, methodName)], [Op(1, 3, "2026-10-12", -150m, statement: 1)]);

        Assert.True(held.Total == expected, method);
    }

    [Fact]
    public void Compute_NoBalanceGiven_CountsFromZeroAndSaysSo()
    {
        var held = Held([Card()], [Statement(1, 3, "2026-01-29", "2026-11-28", verified: false)],
            [Op(1, 3, "2026-01-29", -50m, statement: 1), Op(2, 3, "2026-02-10", -20m, statement: 1), Op(3, 3, "2026-03-01", 30m, statement: 1)]);

        Assert.Equal((-40m, false, HeldIssueKind.OpeningUnknown, Day("2026-01-29")),
            (held.Total, held.Accounts[0].FromStatement, held.Issues.Single().Kind, held.Issues.Single().From));
    }

    [Fact]
    public void Compute_StatementThatDoesNotAddUp_IsReported() =>
        Assert.Equal(HeldIssueKind.NotVerified,
            Held([Chequing()], [Statement(1, 1, "2026-03-01", "2026-03-31", 100m, 900m, verified: false)], [Op(1, 1, "2026-03-05", 700m, statement: 1)]).Issues.Single().Kind);

    [Fact]
    public void Compute_WeeksWithoutStatementAfterTheBalance_AreAGap()
    {
        // The balance is known on January 31; the next file starts on March 15.
        var held = Held([Chequing()], [Statement(1, 1, "2026-01-01", "2026-01-31", 0m, 100m), Statement(2, 1, "2026-03-15", "2026-03-31")],
            [Op(1, 1, "2026-01-10", 100m, statement: 1), Op(2, 1, "2026-03-20", -30m, statement: 2)]);

        Assert.Equal((70m, HeldIssueKind.Gap, Day("2026-02-01"), Day("2026-03-14")),
            (held.Total, held.Issues.Single().Kind, held.Issues.Single().From, held.Issues.Single().To));
    }

    [Fact]
    public void Compute_QuietDaysBetweenTwoExports_AreNoGap() =>
        Assert.Empty(Held([Chequing()], [Statement(1, 1, "2026-01-01", "2026-01-31", 0m, 100m), Statement(2, 1, "2026-02-20", "2026-03-31", 100m, 70m)],
            [Op(1, 1, "2026-01-10", 100m, statement: 1), Op(2, 1, "2026-03-20", -30m, statement: 2)]).Issues);

    [Fact]
    public void Compute_GapBeforeTheLatestBalance_DoesNotMatter() =>
        Assert.Empty(Held([Chequing()], [Statement(1, 1, "2025-01-01", "2025-01-31", 0m, 100m), Statement(2, 1, "2026-03-01", "2026-03-31", 100m, 70m)],
            [Op(1, 1, "2025-01-10", 100m, statement: 1), Op(2, 1, "2026-03-20", -30m, statement: 2)]).Issues);

    [Fact]
    public void Compute_AccountWithoutAnyData_IsLeftOut()
    {
        var held = Held([Chequing(), Savings()], [], [Op(1, 1, "2026-03-01", 50m)]);

        Assert.Equal((1, 50m), (held.Accounts.Count, held.Total));
    }

    // ------------------------------------------------------------------------------------------------ currencies

    [Fact]
    public void Compute_AccountsInTwoCurrencies_ConvertedToTheDisplayCurrency()
    {
        var held = Held([Chequing(1, "EUR"), Savings()], [], [Op(1, 1, "2026-03-01", 100m, currency: "EUR"), Op(2, 2, "2026-03-01", 50m)]);

        Assert.Equal((200m, 150m, 100m), (held.Total, held.Accounts[0].Converted, held.Accounts[0].Balance));
    }

    [Fact]
    public void Compute_DisplayCurrencyChanged_TotalFollows()
    {
        var held = Held([Chequing(), Savings()], [], [Op(1, 1, "2026-03-01", 90m), Op(2, 2, "2026-03-01", 60m)], "EUR");

        Assert.Equal(("EUR", 100m), (held.Currency, held.Total));
    }

    [Fact]
    public void Compute_CurrencyWithoutRate_LeftOutAndReported()
    {
        var held = Held([Chequing(1, "GBP"), Savings()], [], [Op(1, 1, "2026-03-01", 100m, currency: "GBP"), Op(2, 2, "2026-03-01", 50m)]);

        Assert.Equal((50m, null, HeldIssueKind.NoRate), (held.Total, held.Accounts[0].Converted, held.Issues.Single(i => i.Kind != HeldIssueKind.OpeningUnknown).Kind));
    }

    // ------------------------------------------------------------------------------------------------ movements

    [Fact]
    public void Compute_MovementBetweenOwnAccounts_ChangesNothing()
    {
        var held = Held([Chequing(), Savings()], [Statement(1, 1, "2026-03-01", "2026-03-31", 0m, 400m), Statement(2, 2, "2026-03-01", "2026-03-31", 0m, 100m)],
            [Op(1, 1, "2026-03-01", 500m, statement: 1), Op(2, 1, "2026-03-05", -100m, Categories.Transfers, 1, linked: 3), Op(3, 2, "2026-03-06", 100m, Categories.Transfers, 2, linked: 2)]);

        Assert.Equal((500m, 0), (held.Total, held.Issues.Count));
    }

    public static TheoryData<string, string> SpentFlows => new()
    {
        { "interac-to-someone", Categories.Transfers },
        { "card-of-the-past", Categories.CardSpending },
        { "bill", Categories.Bills },
        { "groceries", "groceries" },
    };

    [Theory]
    [MemberData(nameof(SpentFlows))]
    public void Compute_MoneyThatLeftForGood_IsNotReported(string flow, string category)
    {
        var held = Held([Chequing()], [Statement(1, 1, "2026-03-01", "2026-03-31", 0m, 400m)],
            [Op(1, 1, "2026-03-01", 500m, statement: 1), Op(2, 1, "2026-03-05", -100m, category, 1, brand: "Someone")]);

        Assert.True(held.Total == 400m && held.Issues.Count == 0, flow);
    }

    [Fact]
    public void Compute_InvestmentsNotImported_ReportedNetOfWhatCameBack()
    {
        var held = Held([Chequing()], [Statement(1, 1, "2026-01-01", "2026-06-30", 0m, 3800m)],
        [
            Op(1, 1, "2026-01-02", 5000m, statement: 1),
            Op(2, 1, "2026-02-01", -1000m, Categories.Investments, 1, brand: "Broker"), Op(3, 1, "2026-03-01", -500m, Categories.Investments, 1, brand: "Broker"),
            Op(4, 1, "2026-05-01", 300m, Categories.Investments, 1, brand: "BROKER"),
        ]);

        Assert.Equal((3800m, (HeldIssueKind.HeldElsewhere, (long?)null, "Broker", 1200m, (DateOnly?)Day("2026-02-01"), (DateOnly?)Day("2026-05-01"), 3)),
            (held.Total, Fields(held.Issues.Single())));
    }

    [Fact]
    public void Compute_InvestmentsAllBack_AreNotReported() =>
        Assert.Empty(Held([Chequing()], [Statement(1, 1, "2026-01-01", "2026-06-30", 0m, 100m)],
            [Op(1, 1, "2026-02-01", -1000m, Categories.Investments, 1, brand: "Deposit"), Op(2, 1, "2026-05-01", 1100m, Categories.Investments, 1, brand: "Deposit")]).Issues);

    [Fact]
    public void Compute_InvestmentsInTheirOwnImportedAccount_AreNotReported() =>
        Assert.Empty(Held([Chequing(), Savings()], [Statement(1, 1, "2026-01-01", "2026-06-30", 0m, 0m), Statement(2, 2, "2026-01-01", "2026-06-30", 0m, 1000m)],
            [Op(1, 1, "2026-02-01", -1000m, Categories.Investments, 1, linked: 2), Op(2, 2, "2026-02-01", 1000m, Categories.Investments, 2, linked: 1)]).Issues);

    [Fact]
    public void Compute_CardPaidAfterThePayingAccountsDataStops_CountedAsPaidAlready()
    {
        // The chequing export stops on November 18; the card, exported later, shows two payments on November 28.
        var held = Held([Chequing(), Card()], [Statement(1, 1, "2026-01-01", "2026-11-18", 0m, 1000m), Statement(2, 3, "2026-01-29", "2026-11-28")],
            [Op(1, 3, "2026-11-01", -800m, statement: 2), Op(2, 3, "2026-11-28", 318.40m, Categories.CardPayments, 2), Op(3, 3, "2026-11-28", 155m, Categories.CardPayments, 2)]);

        // Chequing 1,000; the card −800 + 473.40 received; the 473.40 counted as gone from chequing already.
        Assert.Equal((200m, (HeldIssueKind.InTransit, (long?)3, "Card", 473.40m, (DateOnly?)Day("2026-11-28"), (DateOnly?)Day("2026-11-28"), 2)),
            (held.Total, Fields(held.Issues.Single(i => i.Kind == HeldIssueKind.InTransit))));
    }

    public static TheoryData<string, string, long, decimal, decimal, decimal> InTransitSides => new()
    {
        // Received by the card after the chequing data stops: taken out of the total.
        { "received-by-the-card", "2026-11-18", 3, 155m, -155m, 500m },
        // Paid from chequing after the card's data stops: the card owes that much less.
        { "paid-from-chequing", "2026-11-30", 1, -155m, 155m, 655m },
    };

    [Theory]
    [MemberData(nameof(InTransitSides))]
    public void Compute_CardPaymentInTransit_IsWhatTheTotalCountsAsMoved(string side, string chequingEnd, long account, decimal amount, decimal moved, decimal total)
    {
        var held = Held([Chequing(), Card()], [Statement(1, 1, "2026-01-01", chequingEnd, 0m, 500m), Statement(2, 3, "2026-01-01", "2026-11-20", 0m, 0m)],
            [Op(1, account, "2026-11-28", amount, Categories.CardPayments)]);

        Assert.True((held.InTransit, held.Total) == (moved, total), side);
    }

    [Fact]
    public void Compute_CardPaymentInTransit_NamesTheAccountsThatMayShowIt() =>
        Assert.Equal([1L, 2L], Held([Chequing(), Savings(), Card()],
            [Statement(1, 1, "2026-01-01", "2026-11-18", 0m, 1000m), Statement(2, 2, "2026-01-01", "2026-11-13", 0m, 50m), Statement(3, 3, "2026-01-29", "2026-11-28")],
            [Op(1, 3, "2026-11-28", 155m, Categories.CardPayments, 3)]).Issues.Single(i => i.Kind == HeldIssueKind.InTransit).Others);

    [Fact]
    public void Compute_CardPaidWhileThePayingAccountsDataGoesOn_FromAnAccountNotImported()
    {
        var held = Held([Chequing(), Card()], [Statement(1, 1, "2026-01-01", "2026-12-01", 0m, 1000m), Statement(2, 3, "2026-01-01", "2026-11-28")],
            [Op(1, 3, "2026-11-01", -155m, statement: 2), Op(2, 3, "2026-11-10", 155m, Categories.CardPayments, 2)]);

        Assert.Equal((1000m, HeldIssueKind.AccountNotImported, 155m), (held.Total, held.Issues.Single(i => i.Kind != HeldIssueKind.OpeningUnknown).Kind,
            held.Issues.Single(i => i.Kind != HeldIssueKind.OpeningUnknown).Amount));
    }

    [Fact]
    public void Compute_PaymentToACardWhoseDataStoppedBefore_CountsTheDebtSmallerAlready()
    {
        var held = Held([Chequing(), Card()], [Statement(1, 1, "2026-01-01", "2026-11-28", 0m, 700m), Statement(2, 3, "2026-01-01", "2026-11-20", 0m, -300m)],
            [Op(1, 1, "2026-01-02", 1000m, statement: 1), Op(2, 1, "2026-11-28", -300m, Categories.CardPayments, 1), Op(3, 3, "2026-11-02", -300m, statement: 2)]);

        Assert.Equal((700m, HeldIssueKind.InTransit), (held.Total, held.Issues.Single().Kind));
    }

    [Fact]
    public void Compute_PaymentToACardThatIsNotImported_IsReported() =>
        Assert.Equal(HeldIssueKind.CardNotImported, Held([Chequing(), Card()],
            [Statement(1, 1, "2026-01-01", "2026-11-28", 0m, 700m), Statement(2, 3, "2026-01-01", "2026-12-01", 0m, 0m)],
            [Op(1, 1, "2026-01-02", 1000m, statement: 1), Op(2, 1, "2026-06-10", -300m, Categories.CardPayments, 1)]).Issues.Single().Kind);

    [Fact]
    public void Compute_MatchedCardPayment_ChangesNothing()
    {
        var held = Held([Chequing(), Card()], [Statement(1, 1, "2026-01-01", "2026-11-28", 0m, 700m), Statement(2, 3, "2026-01-01", "2026-11-28", 0m, 0m)],
            [Op(1, 1, "2026-06-10", -300m, Categories.CardPayments, 1, linked: 2), Op(2, 3, "2026-06-11", 300m, Categories.CardPayments, 2, linked: 1)]);

        Assert.Equal((700m, 0), (held.Total, held.Issues.Count));
    }

    // ------------------------------------------------------------------------------------------------ invented histories

    /// <summary>
    /// Ten years of invented operations on four accounts: a pay of 2,000 on the 1st of every month and 1,000 moved to
    /// savings on the 2nd, a purchase of 3.17 every day on the card and the card paid in full on the 25th, 200 to a
    /// broker every month, 25 sent to a friend every month. The chequing export starts at zero; savings and the card are
    /// read from their running balances; the broker is not imported.
    /// </summary>
    private static MoneyHeldReport TenYears()
    {
        var months = Enumerable.Range(0, 120).Select(m => new DateOnly(2016, 12, 1).AddMonths(m)).ToList();
        var days = Enumerable.Range(0, months[^1].AddMonths(1).DayNumber - months[0].DayNumber).Select(d => months[0].AddDays(d)).ToList();
        var ops = new List<Transaction>();
        ops.AddRange(months.Select((m, i) => Op(100_000 + i, 1, m.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), 2000m, "salary", 1)));
        ops.AddRange(months.Select((m, i) => Op(200_000 + i, 1, m.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), -1000m, Categories.Transfers, 1, linked: 300_000 + i)));
        ops.AddRange(months.Select((m, i) => Op(300_000 + i, 2, m.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), 1000m, Categories.Transfers, 2, linked: 200_000 + i)));
        ops.AddRange(days.Select((d, i) => Op(400_000 + i, 3, d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), -3.17m, "groceries", 3)));
        ops.AddRange(months.Select((m, i) => Op(500_000 + i, 1, m.AddDays(24).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), -3.17m * 25, Categories.CardPayments, 1, linked: 600_000 + i)));
        ops.AddRange(months.Select((m, i) => Op(600_000 + i, 3, m.AddDays(24).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), 3.17m * 25, Categories.CardPayments, 3, linked: 500_000 + i)));
        ops.AddRange(months.Select((m, i) => Op(700_000 + i, 1, m.AddDays(9).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), -200m, Categories.Investments, 1, brand: "Broker")));
        ops.AddRange(months.Select((m, i) => Op(800_000 + i, 1, m.AddDays(14).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), -25m, Categories.Transfers, 1, brand: "Friend")));
        var (first, last) = (days[0].ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), days[^1].ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        var card = ops.Where(t => t.AccountId == 3).Sum(t => t.Amount);
        return MoneyHeld.Compute([Chequing(), Savings(), Card(), Chequing(4, "EUR")],
            [Statement(1, 1, first, last, opening: 0m), Statement(2, 2, first, last, 0m, 120_000m), Statement(3, 3, first, last, 0m, card)],
            ops, "CAD", Today, Convert);
    }

    [Fact]
    public void Compute_TenYearsOfInventedOperations_AddsEveryAccountExactly()
    {
        var held = TenYears();

        // Chequing: 120 pays of 2,000, less 120 × (1,000 moved + 200 to the broker + 25 to a friend + the card's 79.25).
        Assert.Equal((120 * (2000m - 1000m - 200m - 25m - 79.25m), 120_000m), (held.Accounts[0].Balance, held.Accounts[1].Balance));
    }

    [Fact]
    public void Compute_TenYearsOfInventedOperations_TheCardOwesItsUnpaidDays() =>
        // 3,652 days of 3.17 bought; 120 payments of 25 days' worth.
        Assert.Equal(-(3652 - 120 * 25) * 3.17m, TenYears().Accounts[2].Balance);

    [Fact]
    public void Compute_TenYearsOfInventedOperations_ReportsOnlyTheBroker() =>
        Assert.Equal((HeldIssueKind.HeldElsewhere, (long?)null, "Broker", 24_000m, (DateOnly?)Day("2016-12-10"), (DateOnly?)Day("2026-11-10"), 120),
            Fields(TenYears().Issues.Single()));

    [Fact]
    public void Compute_TenYearsOfInventedOperations_TotalIsTheSumOfTheAccounts() =>
        Assert.Equal(120 * (2000m - 1000m - 200m - 25m - 79.25m) + 120_000m - (3652 - 120 * 25) * 3.17m, TenYears().Total);

    [Fact]
    public void Compute_OneBalanceNothingContradicts_IsNoIssue()
    {
        // As an OFX file gives it: the last balance, the first one counted from it, nothing to check them against.
        var held = Held([Chequing()], [Statement(1, 1, "2026-03-01", "2026-03-31", 100m, 800m, "OFX", verified: false)], [Op(1, 1, "2026-03-05", 700m, statement: 1)]);

        Assert.Equal((800m, 0), (held.Total, held.Issues.Count));
    }
}

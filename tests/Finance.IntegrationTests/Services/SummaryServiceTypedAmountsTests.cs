using System.Globalization;
using System.Text;
using ProductivityApp.Finance.IntegrationTests.Infrastructure;
using ProductivityApp.Finance.Model;
using ProductivityApp.Finance.Services;
using ProductivityApp.Finance.Testing;

namespace ProductivityApp.Finance.IntegrationTests.Services;

/// <summary>Net moved, Start cash and End cash of an account typed by hand in "Transfers over time".</summary>
public sealed class SummaryServiceTypedAmountsTests : IDisposable
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);

    private readonly TestStore _store = new();
    private readonly ExchangeRates _rates;

    public SummaryServiceTypedAmountsTests() => _rates = new ExchangeRates(_store.Db);

    public void Dispose() => _store.Dispose();

    /// <summary>A chequing account whose file gives its balances (1,000 before March, 1,430 after it, 1,400 after April), and savings kept by hand without any.</summary>
    private async Task<(long Chequing, long Savings)> ImportAsync()
    {
        await _store.ImportAsync("chequing.csv", Encoding.UTF8.GetBytes("Date,Description,Amount,Balance\n2026-03-05,Payroll Example,500.00,1500.00\n2026-03-20,Transfer to savings,-70.00,1430.00\n2026-04-02,Transfer to savings,-30.00,1400.00\n"), accountName: "Chequing");
        var savings = _store.AddAccount("Savings", kind: AccountKind.Savings);
        _store.Enter(savings, "2026-03-20", 70m, "From chequing", Categories.Transfers);
        _store.Enter(savings, "2026-04-02", 30m, "From chequing", Categories.Transfers);
        TransferMatcher.Link(_store.Db);
        return (_store.Db.Accounts().Single(a => a.Name == "Chequing").Id, savings);
    }

    private static DateOnly Day(string day) => DateOnly.Parse(day, CultureInfo.InvariantCulture);

    private TimelineLane Lane(long account, string from, string to) =>
        _store.Summaries.Report(Day(from), Day(to), Granularity.Range, "CAD", _rates).Global.Timeline.Lanes.Single(l => l.Account == account);

    private (decimal Start, decimal End) Cash(long account, string from, string to) => (Lane(account, from, to).Cash!.Start, Lane(account, from, to).Cash!.End);

    private void Type(long account, string from, string to, bool atEnd, decimal? amount) =>
        _store.Summaries.SetCash(account, Day(from), Day(to), atEnd, amount, "CAD", _rates);

    [Fact]
    public async Task SetCash_StartOfAnAccountWithoutABalance_CountsEveryPeriodFromIt()
    {
        var (_, savings) = await ImportAsync();

        Type(savings, "2026-03-01", "2026-03-31", atEnd: false, 500m);

        Assert.Equal(new TimelineCash(500m, 570m, "CAD", true, TypedStart: true), Lane(savings, "2026-03-01", "2026-03-31").Cash);
        Assert.Equal((570m, 600m), Cash(savings, "2026-04-01", "2026-04-30"));
        Assert.Equal((500m, 600m), Cash(savings, "2026-01-01", "2026-12-31"));
    }

    [Fact]
    public async Task SetCash_End_IsTheStartOfTheNextPeriod()
    {
        var (_, savings) = await ImportAsync();

        Type(savings, "2026-03-01", "2026-03-31", atEnd: true, 900m);

        Assert.Equal(new TimelineCash(900m, 930m, "CAD", true, TypedStart: true), Lane(savings, "2026-04-01", "2026-04-30").Cash);
        Assert.Equal((830m, 900m), Cash(savings, "2026-03-01", "2026-03-31"));
    }

    [Fact]
    public async Task SetCash_AccountWithBalancesInItsFile_ChangesItsDayAndLeavesTheNextOnesOfTheFile()
    {
        var (chequing, _) = await ImportAsync();

        Type(chequing, "2026-03-01", "2026-03-31", atEnd: true, -12.34m);

        Assert.Equal((1000m, -12.34m), Cash(chequing, "2026-03-01", "2026-03-31"));
        Assert.Equal(1400m, Cash(chequing, "2026-04-01", "2026-04-30").End);
    }

    [Fact]
    public async Task SetCash_NoAmount_GoesBackToTheOneWorkedOut()
    {
        var (_, savings) = await ImportAsync();
        Type(savings, "2026-03-01", "2026-03-31", atEnd: true, 900m);

        Type(savings, "2026-03-01", "2026-03-31", atEnd: true, null);

        Assert.Equal(new TimelineCash(0m, 70m, "CAD", false), Lane(savings, "2026-03-01", "2026-03-31").Cash);
    }

    [Fact]
    public async Task SetCash_PeriodNotOver_AddsTheOperationsThatComeLater()
    {
        var (_, savings) = await ImportAsync();
        var to = Today.AddDays(20);
        _store.Summaries.SetCash(savings, Day("2026-03-01"), to, true, 700m, "CAD", _rates);

        _store.Enter(savings, $"{Today.AddDays(1):yyyy-MM-dd}", 25m, "Interest", Categories.OtherIncome);

        Assert.Equal(725m, _store.Summaries.Report(Day("2026-03-01"), to, Granularity.Range, "CAD", _rates).Global.Timeline.Lanes.Single(l => l.Account == savings).Cash!.End);
    }

    [Fact]
    public async Task SetCash_TypedTwiceOnOneDay_KeepsTheLastOne()
    {
        var (_, savings) = await ImportAsync();
        _store.Summaries.SetCash(savings, Day("2026-03-01"), Today.AddDays(20), true, 700m, "CAD", _rates);

        _store.Summaries.SetCash(savings, Day("2026-03-01"), Today.AddDays(10), true, 800m, "CAD", _rates);

        Assert.Equal(800m, Assert.Single(_store.Db.TypedCash()).Amount);
    }

    [Fact]
    public async Task SetCash_LatestBalance_IsInTheTotalOfTheWindow()
    {
        var (_, savings) = await ImportAsync();

        Type(savings, "2026-04-01", "2026-04-30", atEnd: true, 1000m);

        var held = MoneyHeld.Compute(_store.Db.Accounts(), _store.Db.Statements(), _store.Db.AllTransactions(), "CAD", Today, (amount, _, _, _) => amount, _store.Db.TypedCash());
        Assert.Equal(2400m, held.Total);
        Assert.DoesNotContain(held.Issues, i => i.Kind == HeldIssueKind.OpeningUnknown);
    }

    [Theory]
    [InlineData("1000.00")]
    [InlineData("0.01")]
    [InlineData("-98765.43")]
    public async Task SetCash_TypedInAnotherCurrency_ReadsAsTyped(string amount)
    {
        var (chequing, _) = await ImportAsync();
        var rates = new ExchangeRates(_store.Db, () => "ecb");
        rates.Save(RateSource.Ecb, Encoding.UTF8.GetBytes(RateFiles.EuropeanCentralBankHistory(new(2026, 2, 20), new(2026, 4, 10), ["CAD"], (_, _) => 1.6173m)));
        var euros = _store.AddAccount("Overseas", "EUR");
        _store.Transactions.Create(new("2026-03-12", 60m, "Transfer abroad", Categories.Transfers, null, null, Ends: new(chequing, euros, 40m)));
        var typed = decimal.Parse(amount, CultureInfo.InvariantCulture);

        _store.Summaries.SetCash(euros, Day("2026-03-01"), Day("2026-03-31"), true, typed, "CAD", rates);

        var cash = _store.Summaries.Report(Day("2026-03-01"), Day("2026-03-31"), Granularity.Range, "CAD", rates).Global.Timeline.Lanes.Single(l => l.Account == euros).Cash!;
        Assert.Equal((typed, "CAD"), (cash.End, cash.Currency));
    }

    [Fact]
    public async Task SetNet_OnePeriod_ReplacesWhatItsTransfersComeTo()
    {
        var (_, savings) = await ImportAsync();

        _store.Summaries.SetNet(savings, Day("2026-03-01"), Day("2026-03-31"), 100m, "CAD");

        Assert.Equal((100m, true), (Lane(savings, "2026-03-01", "2026-03-31").Net, Lane(savings, "2026-03-01", "2026-03-31").TypedNet));
        Assert.Equal((30m, false), (Lane(savings, "2026-04-01", "2026-04-30").Net, Lane(savings, "2026-04-01", "2026-04-30").TypedNet));
        Assert.Equal((0m, 70m), Cash(savings, "2026-03-01", "2026-03-31"));
    }

    [Fact]
    public async Task SetNet_ShorterPeriods_AreCountedOnceInALongerOne()
    {
        var (_, savings) = await ImportAsync();
        _store.Summaries.SetNet(savings, Day("2026-03-01"), Day("2026-03-31"), 100m, "CAD");
        _store.Summaries.SetNet(savings, Day("2026-03-15"), Day("2026-03-25"), 5m, "CAD");
        _store.Summaries.SetNet(savings, Day("2026-04-01"), Day("2026-04-30"), -8m, "CAD");

        Assert.Equal((92m, false), (Lane(savings, "2026-01-01", "2026-12-31").Net, Lane(savings, "2026-01-01", "2026-12-31").TypedNet));
    }

    [Theory]
    [InlineData("2026-03-05", "2026-04-02", 130)]
    [InlineData("2026-03-20", "2026-04-30", 130)]
    [InlineData("2026-03-21", "2026-04-30", 30)]
    public async Task SetNet_PeriodPartlyBeforeALongerOne_IsCountedWhenItsOperationsAreInside(string from, string to, decimal net)
    {
        var (_, savings) = await ImportAsync();

        _store.Summaries.SetNet(savings, Day("2026-03-01"), Day("2026-03-31"), 100m, "CAD");

        Assert.Equal((net, false), (Lane(savings, from, to).Net, Lane(savings, from, to).TypedNet));
    }

    [Fact]
    public async Task SetNet_NoAmount_GoesBackToWhatItsTransfersComeTo()
    {
        var (_, savings) = await ImportAsync();
        _store.Summaries.SetNet(savings, Day("2026-03-01"), Day("2026-03-31"), 100m, "CAD");

        _store.Summaries.SetNet(savings, Day("2026-03-01"), Day("2026-03-31"), null, "CAD");

        Assert.Equal((70m, false), (Lane(savings, "2026-03-01", "2026-03-31").Net, Lane(savings, "2026-03-01", "2026-03-31").TypedNet));
    }

    [Fact]
    public async Task DeleteAccount_AmountsTypedForIt_AreDeletedToo()
    {
        var (_, savings) = await ImportAsync();
        Type(savings, "2026-03-01", "2026-03-31", atEnd: true, 900m);
        _store.Summaries.SetNet(savings, Day("2026-03-01"), Day("2026-03-31"), 100m, "CAD");

        _store.Db.DeleteAccount(savings);

        Assert.Empty(_store.Db.TypedCash());
        Assert.Empty(_store.Db.TypedNets());
    }

    [Fact]
    public async Task SetCash_UnknownAccount_IsRefused()
    {
        await ImportAsync();

        Assert.Throws<ArgumentException>(() => Type(999, "2026-03-01", "2026-03-31", atEnd: true, 1m));
    }
}

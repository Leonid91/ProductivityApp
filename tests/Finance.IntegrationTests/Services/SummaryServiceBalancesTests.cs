using System.Text;
using ProductivityApp.Finance.IntegrationTests.Infrastructure;
using ProductivityApp.Finance.Model;
using ProductivityApp.Finance.Parsing;
using ProductivityApp.Finance.Services;
using Bank = ProductivityApp.Finance.Testing.CaisseEpargneExportGenerator;

namespace ProductivityApp.Finance.IntegrationTests.Services;

/// <summary>The balance of each account at the start and at the end of a period, beside its transfers, whatever the bank, the file and the period.</summary>
public sealed class SummaryServiceBalancesTests : IDisposable
{
    private const string Chequing = "Date,Description,Amount,Balance\n2026-03-05,Payroll Example,500.00,1500.00\n2026-03-20,Transfer to savings,-70.00,1430.00\n2026-04-02,Transfer to savings,-30.00,1400.00\n";

    private readonly TestStore _store = new();

    public void Dispose() => _store.Dispose();

    private static byte[] Csv(string text) => Encoding.UTF8.GetBytes(text);

    /// <summary>The chequing account, and a savings account kept by hand that its transfers go to: no file gives its balance.</summary>
    private async Task ImportAsync(string currency = "CAD")
    {
        await _store.ImportAsync("chequing.csv", Csv(Chequing), currency, accountName: "Chequing");
        var savings = _store.AddAccount("Savings", currency, AccountKind.Savings);
        _store.Enter(savings, "2026-03-20", 70m, "From chequing", Categories.Transfers);
        _store.Enter(savings, "2026-04-02", 30m, "From chequing", Categories.Transfers);
        TransferMatcher.Link(_store.Db);
    }

    private TransferTimeline Timeline(string from, string to, Granularity granularity = Granularity.Range) =>
        _store.Summaries.Report(DateOnly.Parse(from), DateOnly.Parse(to), granularity, "CAD", new ExchangeRates(_store.Db)).Global.Timeline;

    private TimelineCash? Cash(string account, string from, string to, Granularity granularity = Granularity.Range) =>
        Timeline(from, to, granularity).Lanes.Single(l => l.Name == account).Cash;

    [Theory]
    [InlineData("2026-03-01", "2026-03-31", 1000, 1430)]
    [InlineData("2026-03-06", "2026-03-20", 1500, 1430)]
    [InlineData("2026-03-21", "2026-04-02", 1430, 1400)]
    [InlineData("2026-01-01", "2026-12-30", 1000, 1400)]
    public async Task Report_AnyPeriod_GivesTheBalanceOfAnAccountAtItsStartAndEnd(string from, string to, decimal start, decimal end)
    {
        await ImportAsync();

        Assert.Equal(new TimelineCash(start, end, "CAD", true), Cash("Chequing", from, to));
    }

    [Fact]
    public async Task Report_AccountWithoutABalance_CountsItFromZeroAndNamesIt()
    {
        await ImportAsync();

        Assert.Equal(new TimelineCash(70m, 100m, "CAD", false), Cash("Savings", "2026-04-01", "2026-04-30", Granularity.Month));
        Assert.Equal(["Savings"], Timeline("2026-04-01", "2026-04-30").CountedFromZero);
    }

    [Fact]
    public async Task Report_NextPeriod_StartsFromWhatTheOneBeforeEndedWith()
    {
        await ImportAsync();

        Assert.Equal(Cash("Chequing", "2026-03-01", "2026-03-31", Granularity.Month)!.End, Cash("Chequing", "2026-04-01", "2026-04-30", Granularity.Month)!.Start);
    }

    [Fact]
    public async Task Report_MoneySentOutside_GivesTheOutsideNoBalance()
    {
        await ImportAsync();
        _store.Enter(_store.Db.Accounts().Single(a => a.Name == "Savings").Id, "2026-03-25", -10m, "To a friend", Categories.Transfers);

        Assert.Null(Timeline("2026-03-01", "2026-03-31").Lanes.Single(l => l.Outside).Cash);
    }

    [Fact]
    public async Task Report_AccountWithoutAnExchangeRate_GivesItsBalanceInItsOwnCurrency()
    {
        await ImportAsync();
        var other = _store.AddAccount("Overseas", "XAF");
        var chequing = _store.Db.Accounts().Single(a => a.Name == "Chequing").Id;
        _store.Transactions.Create(new("2026-03-12", 60m, "Transfer abroad", Categories.Transfers, null, null, Ends: new(chequing, other, 30000m)));

        var cash = Cash("Overseas", "2026-03-01", "2026-03-31")!;

        Assert.Equal(("XAF", 0m, 30000m), (cash.Currency, cash.Start, cash.End));
    }

    [Fact]
    public async Task Report_UpToToday_EndsWithTheBalancesOfTheWindow()
    {
        await ImportAsync();
        var today = DateOnly.FromDateTime(DateTime.Today);

        var held = MoneyHeld.Compute(_store.Db.Accounts(), _store.Db.Statements(), _store.Db.AllTransactions(), "CAD", today, (amount, _, _, _) => amount);

        Assert.Equal(held.Accounts.OrderBy(a => a.Id).Select(a => a.Balance),
            _store.Summaries.Report(new(2026, 1, 1), today, Granularity.Range, "CAD", new ExchangeRates(_store.Db)).Global.Timeline.Lanes.OrderBy(l => l.Account).Select(l => l.Cash!.End));
    }

    [Fact]
    public async Task ParseAsync_DeferredPurchasesBetweenTwoBalances_AreNotAMismatch()
    {
        var caisse = _store.AddBank("Caisse d'Epargne", BankingSystem.France, "EUR", "France");
        var draft = await _store.ParseAsync("operations.csv", Bank.Csv(), caisse);
        var counted = draft.Rows.Where(r => !r.Deferred).Sum(r => r.Amount);
        var around = $"Solde en debut de periode;1000.00\n{Encoding.UTF8.GetString(Bank.Csv()).TrimStart('\uFEFF').TrimEnd()}\nSolde en fin de periode;{FormattableString.Invariant($"{1000m + counted:0.00}")}\n";

        var checkedDraft = await _store.ParseAsync("balances.csv", Csv(around), caisse);

        Assert.Equal((VerificationStatus.Verified, 1000m, 1000m + counted), (checkedDraft.Parse.Status, checkedDraft.Parse.OpeningBalance, checkedDraft.Parse.ClosingBalance));
    }
}

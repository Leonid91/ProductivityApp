using System.Text;
using ProductivityApp.Finance.IntegrationTests.Infrastructure;
using ProductivityApp.Finance.Model;
using ProductivityApp.Finance.Parsing;
using ProductivityApp.Finance.Services;
using Bank = ProductivityApp.Finance.Testing.CaisseEpargneExportGenerator;

namespace ProductivityApp.Finance.IntegrationTests.Services;

/// <summary>The balance of the accounts from the start of a period to its end, whatever the bank, the file and the period.</summary>
public sealed class SummaryServiceBalancesTests : IDisposable
{
    private const string Chequing = "Date,Description,Amount,Balance\n2026-03-05,Payroll Example,500.00,1500.00\n2026-03-20,Bookshop,-70.00,1430.00\n2026-04-02,Bakery,-30.00,1400.00\n";
    private const string Card = "Date,Card,Description,Amount\n2026-03-08,1234,Cinema,-25.00\n2026-04-09,1234,Museum,-15.00\n";

    private readonly TestStore _store = new();

    public void Dispose() => _store.Dispose();

    private static byte[] Csv(string text) => Encoding.UTF8.GetBytes(text);

    private PeriodReport Report(string from, string to, Granularity granularity = Granularity.Range) =>
        _store.Summaries.Report(DateOnly.Parse(from), DateOnly.Parse(to), granularity, "CAD", new ExchangeRates(_store.Db));

    [Theory]
    [InlineData("2026-03-01", "2026-03-31", 1000, 1430, 430)]
    [InlineData("2026-03-06", "2026-03-19", 1500, 1500, 0)]
    [InlineData("2026-03-20", "2026-04-02", 1500, 1400, -100)]
    [InlineData("2026-01-01", "2026-12-30", 1000, 1400, 400)]
    public async Task Report_AnyPeriod_GivesTheBalanceAtItsStartAndEnd(string from, string to, decimal start, decimal end, decimal change)
    {
        await _store.ImportAsync("chequing.csv", Csv(Chequing));

        var held = Report(from, to).Global.Held!;

        Assert.Equal((start, end, change), (held.Start, held.End, held.Change));
        Assert.Empty(held.Unknown);
    }

    [Fact]
    public async Task Report_AccountWithoutABalance_CountsItFromZeroAndNamesIt()
    {
        await _store.ImportAsync("chequing.csv", Csv(Chequing), accountName: "Chequing");
        await _store.ImportAsync("card.csv", Csv(Card), kind: AccountKind.CreditCard, accountName: "Card");

        var held = Report("2026-03-01", "2026-03-31", Granularity.Month).Global.Held!;

        Assert.Equal((1000m, 1405m), (held.Start, held.End));
        Assert.Equal(new UnknownBalance("Card", false), Assert.Single(held.Unknown));
    }

    [Fact]
    public async Task Report_SeveralBanks_GivesEachItsOwnAndAllOfThemTogether()
    {
        var other = _store.AddBank("Northwind Bank");
        await _store.ImportAsync("chequing.csv", Csv(Chequing));
        await _store.ImportAtAsync(other, "other.csv", Csv("Date,Description,Amount,Balance\n2026-03-10,Rent received,80.00,280.00\n2026-03-12,Bus,-5.00,275.00\n"));

        var report = Report("2026-03-01", "2026-03-31", Granularity.Month);

        Assert.Equal([(1000m, 1430m), (200m, 275m)], report.Banks.Select(b => (b.Summary.Held!.Start, b.Summary.Held.End)));
        Assert.Equal((1200m, 1705m), (report.Global.Held!.Start, report.Global.Held.End));
    }

    [Fact]
    public async Task Report_NextPeriod_StartsFromWhatTheOneBeforeEndedWith()
    {
        await _store.ImportAsync("chequing.csv", Csv(Chequing));

        Assert.Equal(Report("2026-03-01", "2026-03-31", Granularity.Month).Global.Held!.End, Report("2026-04-01", "2026-04-30", Granularity.Month).Global.Held!.Start);
    }

    [Fact]
    public async Task Report_UpToToday_EndsWithTheTotalOfTheWindow()
    {
        await _store.ImportAsync("chequing.csv", Csv(Chequing));
        await _store.ImportAsync("card.csv", Csv(Card), kind: AccountKind.CreditCard);
        var today = DateOnly.FromDateTime(DateTime.Today);

        var total = MoneyHeld.Compute(_store.Db.Accounts(), _store.Db.Statements(), _store.Db.AllTransactions(), "CAD", today, (amount, _, _, _) => amount).Total;

        Assert.Equal(total, _store.Summaries.Report(new(2026, 1, 1), today, Granularity.Range, "CAD", new ExchangeRates(_store.Db)).Global.Held!.End);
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

using System.Text;
using ProductivityApp.Finance.IntegrationTests.Infrastructure;
using ProductivityApp.Finance.Model;
using ProductivityApp.Finance.Services;
using Bank = ProductivityApp.Finance.Testing.CaisseEpargneExportGenerator;

namespace ProductivityApp.Finance.IntegrationTests.Services;

/// <summary>
/// An account whose file holds the purchases of its deferred debit cards and the debits that pay them: the debits count,
/// in the month they are made; the purchases are shown, in a total of their own.
/// </summary>
public sealed class ImportServiceDeferredCardsTests : IDisposable
{
    private static readonly DateOnly January = new(2026, 1, 1), February = new(2026, 2, 1), March = new(2026, 3, 1), April = new(2026, 4, 1);

    private readonly TestStore _store = new();
    private readonly long _caisse;

    public ImportServiceDeferredCardsTests() => _caisse = _store.AddBank("Caisse d'Epargne", BankingSystem.France, "EUR", "France");

    public void Dispose() => _store.Dispose();

    /// <summary>The export imported into an account of its own.</summary>
    private async Task<Account> ImportedAsync(byte[]? file = null, string name = "operations.csv")
    {
        await _store.ImportAtAsync(_caisse, name, file ?? Bank.Csv(), "EUR", accountName: "Current");
        return _store.Db.Accounts().Single(a => a.Name == "Current");
    }

    private PeriodSummary Month(DateOnly first) => _store.Summarize(first, first.AddMonths(1).AddDays(-1), currency: "EUR");

    private string[] Deferred() => [.. _store.Db.AllTransactions().Where(t => t.Deferred).OrderByDescending(t => t.Date).Select(t => t.RawLabel)];

    [Theory]
    [InlineData("operations.csv")]
    [InlineData("operations.ods")]
    public async Task ParseAsync_ExportWithTheDebits_MarksOnlyThePurchases(string name)
    {
        var files = new Dictionary<string, byte[]> { ["operations.csv"] = Bank.Csv(), ["operations.ods"] = Bank.OpenDocument() };

        var draft = await _store.ParseAsync(name, files[name], _caisse);

        Assert.Equal((Bank.Operations.Length, true), (draft.Rows.Count, draft.DeferredCard));
        Assert.Equal(Bank.Purchases, draft.Rows.Where(r => r.Deferred).OrderByDescending(r => r.Date).Select(r => r.Label));
    }

    [Fact]
    public async Task Commit_SameExportInANorthAmericanBank_HasNoDeferredExpenses()
    {
        await _store.ImportAtAsync(_store.AddBank("Northwind Bank", BankingSystem.NorthAmerica, "CAD", "Canada"), "operations.csv", Bank.Csv(), "CAD", accountName: "Current");

        var year = _store.Summarize(new(2026, 1, 1), new(2026, 12, 31), currency: "CAD");

        Assert.Equal((0m, true, 0), (year.DeferredExpenses, year.Deferred is null, year.Transactions.Count(t => t.Deferred)));
    }

    [Fact]
    public async Task Report_FrenchAndNorthAmericanBanks_OnlyTheFrenchOneHasDeferredCharts()
    {
        await ImportedAsync();
        await _store.ImportAtAsync(_store.AddBank("Northwind Bank", BankingSystem.NorthAmerica, "EUR", "Canada"), "operations.ods", Bank.OpenDocument(), "EUR", accountName: "Chequing");

        var report = _store.Summaries.Report(new(2026, 1, 1), new(2026, 12, 31), Granularity.Year, "EUR", new ExchangeRates(_store.Db));

        Assert.Equal(["Caisse d'Epargne"], report.Banks.Where(b => b.Summary.Deferred is not null).Select(b => b.Name));
    }

    [Fact]
    public async Task Commit_ExportWithTheDebits_MakesItACurrentAccountWithADeferredCard()
    {
        var account = await ImportedAsync();

        Assert.Equal((AccountKind.DeferredBank, string.Join('|', Bank.Purchases)), (account.Kind, string.Join('|', Deferred())));
    }

    public static TheoryData<DateOnly, decimal, decimal, decimal> Months => new()
    {
        { January, 319.99m, 1800m, 67.50m },
        { February, 95.50m, 20m, 8.50m },
        { March, 20.50m, 0m, 22.20m },
    };

    [Theory]
    [MemberData(nameof(Months))]
    public async Task Summarize_EachMonth_CountsTheDebitAndTotalsThePurchasesApart(DateOnly first, decimal expenses, decimal earnings, decimal deferred)
    {
        await ImportedAsync();

        var month = Month(first);

        Assert.Equal((expenses, earnings, earnings - expenses, deferred), (month.Expenses, month.Earnings, month.Balance, month.DeferredExpenses));
    }

    [Fact]
    public async Task Summarize_January_ListsThePurchasesAndLeavesThemOutOfEveryPart()
    {
        await ImportedAsync();

        var january = Month(January);

        Assert.Equal((6, 3), (january.Transactions.Count, january.Transactions.Count(t => t.Deferred)));
        Assert.Equal((319.99m, 319.99m), (january.ByCategory.Sum(s => s.Amount), january.Series.Sum(b => b.Expenses)));
    }

    [Fact]
    public async Task Summarize_January_DetailsThePurchasesByCategoryAndByBrand()
    {
        await ImportedAsync();

        var charts = Month(January).Deferred;

        Assert.NotNull(charts);
        Assert.Equal([35.50m, 20m, 12m], charts.ByCategory.Select(s => s.Amount));
        Assert.Equal([35.50m, 20m, 12m], charts.ByBrand.Select(s => s.Amount));
        Assert.Equal((67.50m, 1d), (charts.ByTopCategory.Sum(s => s.Amount), Math.Round(charts.ByTopCategory.Sum(s => s.Share), 9)));
    }

    [Fact]
    public async Task Summarize_January_LeavesThePurchasesOutOfTheChartsOfTheExpenses()
    {
        await ImportedAsync();

        var january = Month(January);

        Assert.Equal([300m, 19.99m], january.ByBrand.Select(s => s.Amount));
    }

    [Fact]
    public async Task Summarize_TaggedPurchase_IsInTheDeferredTagsOnly()
    {
        await ImportedAsync();
        var tags = new TagService(_store.Db);
        var tag = tags.Create("Books", null);
        tags.SetOperationTags(_store.Db.AllTransactions().Single(t => t.RawLabel == "CB LIBRAIRIE DU PORT" && t.Deferred).Id, [tag.Id]);

        var january = Month(January);

        Assert.Equal([("Books", 20m)], january.Deferred!.TagPie.Select(s => (s.Label, s.Amount)));
        Assert.Empty(january.TagPie);
    }

    [Fact]
    public async Task Summarize_SubscriptionPaidByTheCard_IsInTheDeferredRecurringPaymentsOnly()
    {
        await ImportedAsync();
        var purchase = _store.Db.AllTransactions().Single(t => t.RawLabel == "CB PHARMACIE DU LAC");
        _store.Transactions.Update(purchase.Id, new TransactionInput("2026-02-10", -8.50m, "Example Stream", "subscriptions", purchase.AccountId, null));

        var february = Month(February);

        Assert.Equal([("Example Stream", 8.50m)], february.Deferred!.RecurringPie.Select(s => (s.Label, s.Amount)));
        Assert.Equal(0m, february.RecurringExpenses);
    }

    [Fact]
    public void Summarize_AccountWithoutADeferredCard_HasNoDeferredCharts()
    {
        _store.Enter(_store.AddAccount(), "2026-01-05", -10m, "Bakery", "groceries");

        Assert.Null(_store.Summarize(January, new(2026, 1, 31)).Deferred);
    }

    [Fact]
    public async Task Summarize_January_GivesThePurchasesOfEachDay()
    {
        await ImportedAsync();

        var days = Month(January).Series.Where(b => b.Deferred != 0).Select(b => (b.Key, b.Deferred, b.Expenses));

        Assert.Equal([("2026-01-08", 20m, 0m), ("2026-01-15", 35.50m, 0m), ("2026-01-30", 12m, 0m)], days);
    }

    [Fact]
    public async Task Summarize_Year_GivesThePurchasesOfEachMonth()
    {
        await ImportedAsync();

        var year = _store.Summarize(January, new(2026, 12, 31), Granularity.Year, "EUR");

        Assert.Equal((98.20m, 435.99m), (year.DeferredExpenses, year.Expenses));
        Assert.Equal([67.50m, 8.50m, 22.20m], year.Series.Take(3).Select(b => b.Deferred));
    }

    [Fact]
    public async Task Commit_NextFileWithTheDebitThatWasToCome_CountsItAndKeepsThePurchasesDeferred()
    {
        var account = await ImportedAsync();

        await _store.ImportIntoAsync(account.Id, "april.csv", Bank.Csv([Bank.AprilDebit]), "EUR");

        Assert.Equal((22.20m, 20.50m), (Month(April).Expenses, Month(March).Expenses));
        Assert.Equal(Bank.Purchases, Deferred());
    }

    [Fact]
    public async Task Commit_FileWithoutTheDebits_CountsThePurchasesTheirOwnDay()
    {
        await ImportedAsync(Bank.Csv(Bank.Operations.Where(o => !o[0].StartsWith("DEBIT DIFFERE", StringComparison.Ordinal))));

        Assert.Equal((87.49m, 0m), (Month(January).Expenses, Month(January).DeferredExpenses));
    }

    [Fact]
    public async Task Commit_PurchasesAlreadyThereWithoutTheirDebitDay_ReceiveIt()
    {
        var plain = "Date;Libelle;Montant\r\n" + string.Concat(Bank.Operations.Select(o => $"{o[6]};{o[0]};{o[4]}{o[5]}\r\n"));
        var account = await ImportedAsync(Encoding.UTF8.GetBytes(plain), "plain.csv");
        Assert.Empty(Deferred());

        var result = await _store.ImportIntoAsync(account.Id, "operations.csv", Bank.Csv(), "EUR");

        Assert.Equal(0, result.Added);
        Assert.Equal(Bank.Purchases, Deferred());
    }

    [Fact]
    public async Task Delete_DebitOfTheCard_CountsItsPurchasesAgain()
    {
        await ImportedAsync();

        _store.Transactions.Delete(_store.Db.AllTransactions().Single(t => t.Amount == -20.50m).Id);

        Assert.Equal((8.50m + 40m + 55.50m, 0m), (Month(February).Expenses, Month(February).DeferredExpenses));
    }

    [Fact]
    public async Task Commit_CreditCardOfAnotherAccountOnTheSameDays_StillCountsTheDebits()
    {
        var card = _store.AddAccountAt(_caisse, "Other card", "EUR", AccountKind.CreditCard);
        _store.Enter(card, "2026-01-01", -5m, "Bakery", "groceries");
        _store.Enter(card, "2026-03-31", -5m, "Bakery", "groceries");

        await ImportedAsync();

        Assert.Equal((95.50m, 8.50m), (Month(February).Expenses, Month(February).DeferredExpenses));
    }

    [Fact]
    public async Task ParseAsync_SameExportInTheCanadianSystem_CountsEverything()
    {
        var draft = await _store.ParseAsync("operations.csv", Bank.Csv());

        Assert.DoesNotContain(draft.Rows, r => r.Deferred || r.Booked != r.Date);
    }
}

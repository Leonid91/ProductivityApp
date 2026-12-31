using ProductivityApp.Finance.IntegrationTests.Infrastructure;
using ProductivityApp.Finance.Model;
using ProductivityApp.Finance.Pdf;
using ProductivityApp.Finance.Reports;
using ProductivityApp.Finance.Services;
using ProductivityApp.Finance.Testing;

namespace ProductivityApp.Finance.IntegrationTests.Reports;

/// <summary>The PDF report of a period, read back with the app's own PDF reader: what it says, and only the views chosen.</summary>
public sealed class ReportBuilderTests : IDisposable
{
    private static readonly DateTime Made = new(2026, 4, 1);

    private readonly TestStore _store = new();

    public ReportBuilderTests()
    {
        var chequing = _store.AddAccount("Chequing");
        var savings = _store.AddAccount("Savings", kind: AccountKind.Savings);
        _store.Enter(chequing, "2026-03-03", -86.12m, "Sobeys", "groceries");
        _store.Enter(chequing, "2026-03-09", -131.06m, "Hydro One", "housing");
        _store.Enter(chequing, "2026-03-15", 2140.55m, "Example Corp", "salary");
        _store.Enter(chequing, "2026-03-20", -250m, "To savings", Categories.Transfers);
        _store.Enter(savings, "2026-03-20", 250m, "From chequing", Categories.Transfers);
        TransferMatcher.Link(_store.Db);
    }

    public void Dispose() => _store.Dispose();

    private PeriodReport March() => _store.Summaries.Report(new(2026, 3, 1), new(2026, 3, 31), Granularity.Month, "CAD", new ExchangeRates(_store.Db));

    private static async Task<string> TextOf(byte[] pdf) =>
        string.Join(' ', (await PdfReader.ReadAsync(pdf, TestContext.Current.CancellationToken)).SelectMany(p => p.Words).Select(w => w.Text));

    [Fact]
    public async Task Build_MonthSummary_SaysThePeriodAndItsTotals()
    {
        var summary = _store.Summarize(new(2026, 3, 1), new(2026, 3, 31));

        var text = await TextOf(ReportBuilder.Build(summary, "DD month YYYY", Made));

        Assert.Contains("March", text);
        Assert.Contains("Expenses per category", text);
        Assert.Contains(Formatting.Money(217.18m, "CAD").Replace("−", ""), text);
        Assert.Contains(Formatting.Money(2140.55m, "CAD").Replace("−", ""), text);
    }

    [Fact]
    public void FileName_MonthSummary_IsNamedAfterTheMonth()
    {
        var summary = _store.Summarize(new(2026, 3, 1), new(2026, 3, 31));

        Assert.Equal("Finances 2026-03.pdf", ReportBuilder.FileName(summary));
    }

    [Fact]
    public async Task Build_EveryViewByDefault_HoldsStatementsAnalyticsAndTransfersButNotTheSummary()
    {
        var text = await TextOf(ReportBuilder.Build(March(), "dd MMMM yyyy", Made, new ReportBuilder.Options()));

        Assert.Contains("Brand Name", text);
        Assert.Contains("Expenses per category", text);
        Assert.Contains("Transfers over time", text);
        Assert.DoesNotContain("Summary", text);
    }

    public static TheoryData<ReportBuilder.Parts, string[], string[]> ChosenViews => new()
    {
        { new(Summary: true, Statements: false, Analytics: false, Transfers: false), ["Summary", "Balance"], ["Brand Name", "Expenses per category", "Transfers over time"] },
        { new(Summary: false, Statements: true, Analytics: false, Transfers: false), ["Brand Name"], ["Expenses per category", "Transfers over time"] },
        { new(Summary: false, Statements: false, Analytics: true, Transfers: false), ["Expenses per category"], ["Brand Name", "Transfers over time"] },
        { new(Summary: false, Statements: false, Analytics: false, Transfers: true), ["Transfers over time", "Inside a bank"], ["Brand Name", "Expenses per category"] },
    };

    [Theory]
    [MemberData(nameof(ChosenViews))]
    public async Task Build_ViewsChosen_HoldsThoseViewsOnly(ReportBuilder.Parts parts, string[] present, string[] absent)
    {
        var text = await TextOf(ReportBuilder.Build(March(), "dd MMMM yyyy", Made, new ReportBuilder.Options(), parts));

        Assert.All(present, phrase => Assert.Contains(phrase, text, StringComparison.Ordinal));
        Assert.All(absent, phrase => Assert.DoesNotContain(phrase, text, StringComparison.Ordinal));
    }

    [Fact]
    public void Build_TransfersWithTheDrawingOfTheScreen_EmbedsTheDrawingAsAPicture()
    {
        var parts = new ReportBuilder.Parts(Summary: false, Statements: false, Analytics: false, Transfers: true);
        const string drawing = """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 1000 437.5" font-family="Inter"><rect x="10" y="10" width="980" height="400" fill="#2468c0"/><text x="20" y="40">Lane</text></svg>""";
        var report = March();
        Assert.NotEmpty(report.Global.Timeline.Lanes);

        var plain = ReportBuilder.Build(report, "dd MMMM yyyy", Made, new ReportBuilder.Options(), parts);
        var drawn = ReportBuilder.Build(report, "dd MMMM yyyy", Made, new ReportBuilder.Options(), parts, drawing);

        Assert.True(drawn.Length > plain.Length + 200, $"{plain.Length} then {drawn.Length} bytes");
    }

    [Fact]
    public async Task Build_Statements_TitlesEachTableWithItsRowsAndItsTotal()
    {
        var parts = new ReportBuilder.Parts(Summary: false, Statements: true, Analytics: false, Transfers: false);

        var text = await TextOf(ReportBuilder.Build(March(), "dd MMMM yyyy", Made, new ReportBuilder.Options(), parts));

        // Sobeys under its title, the electricity with the recurring payments, the salary in the income table, each table
        // with its total (the transfer to savings in the fourth). (Figures in aligned digits are not read
        // back by the app's reader: the titles and the wording of their totals are.)
        Assert.Matches(@"Non-recurring expenses .*Sobeys .*Recurring payments & subscriptions .*Hydro One .*Income .*Example Corp", text);
        Assert.Equal(4, System.Text.RegularExpressions.Regex.Matches(text, "Total this month").Count);
    }

    [Fact]
    public async Task Build_Analytics_DrawsIncomeAndExpensesSideBySideAndTheExpensesOfEachCategoryOverTime()
    {
        var parts = new ReportBuilder.Parts(Summary: false, Statements: false, Analytics: true, Transfers: false);

        var text = await TextOf(ReportBuilder.Build(March(), "dd MMMM yyyy", Made, new ReportBuilder.Options(), parts));

        Assert.Contains("Income and expenses per day", text);
        Assert.Contains("Expenses per category, per day", text);
        Assert.Matches(@"Expenses per category, per day .*Five largest together .*Housing .*Groceries .*Every expense", text);
    }

    [Fact]
    public void CategoryLines_AYear_OnePointAMonthForEachOfTheFiveLargestAndTheirTotal()
    {
        using var store = new TestStore();
        var account = store.AddAccount("Chequing");
        string[] categories = ["groceries", "housing", "transport", "restaurants", "health", "shopping"];
        for (var i = 0; i < categories.Length; i++) store.Enter(account, $"2026-0{i + 1}-10", -(100m - i * 10), "Shop " + i, categories[i]);
        var year = store.Summarize(new(2026, 1, 1), new(2026, 12, 31), Granularity.Year);

        var lines = SvgCharts.CategoryLines(year, year.Transactions, year.ByTopCategory, topLevel: true);

        Assert.Equal("month", lines.Unit);
        Assert.Equal(12, lines.Labels.Length);
        Assert.Equal(6, lines.Lines.Count);
        Assert.Equal(100 + 90 + 80 + 70 + 60, lines.Lines[0].Values.Sum(), 6);
        Assert.Equal(100, lines.Lines[1].Values[0], 6);
        Assert.DoesNotContain(lines.Lines, l => l.Values.Sum() == 50);
    }

    [Fact]
    public async Task Build_AllBanksTogether_DrawsTheirExpensesOnTheScaleOfTheirAmounts()
    {
        var other = _store.AddAccountAt(_store.AddBank("Northwind Bank"));
        _store.Enter(other, "2026-03-11", -3400m, "Garage", "transport");

        var text = await TextOf(ReportBuilder.Build(March(), "YYYY-MM-DD", Made, new ReportBuilder.Options()));

        // The scale of each chart of the last part, "All banks": "$4,000" at its top, not the few dollars of an empty one.
        var all = text[text.LastIndexOf("Expenses per category, per day", StringComparison.Ordinal)..];
        Assert.Contains("$4,000", all);
    }

    [Fact]
    public async Task Build_YearsOfOperations_EveryRowAndEveryBrandInThePdf()
    {
        using var store = new TestStore();
        var account = store.AddAccount("Chequing");
        // 300 expenses at 150 brands over three years: more rows and more brands than any page holds.
        for (var i = 0; i < 300; i++)
            store.Enter(account, new DateOnly(2023, 1, 1).AddDays(i * 3).ToString("yyyy-MM-dd"), -(10m + i), $"Brand {i % 150:000}", "shopping");
        var report = store.Summaries.Report(new(2023, 1, 1), new(2025, 12, 31), Granularity.Range, "CAD", new ExchangeRates(store.Db));

        var pdf = ReportBuilder.Build(report, "dd MMMM yyyy", Made, new ReportBuilder.Options(BrandPieShowAll: true));
        var text = await TextOf(pdf);

        // Each brand twice in the tables (no row cut between two pages, none lost), then once in the legend of the brand pie.
        Assert.Equal(450, System.Text.RegularExpressions.Regex.Matches(text, @"\bBrand \d{3}\b").Count);
        Assert.All(Enumerable.Range(0, 150), i => Assert.Contains($"Brand {i:000}", text));
    }

    [Fact]
    public async Task Build_PurchasesOfADeferredCard_AreInATableOfTheirOwn()
    {
        using var store = new TestStore();
        var caisse = store.AddBank("Caisse d'Epargne", BankingSystem.France, "EUR", "France");
        await store.ImportAtAsync(caisse, "operations.csv", CaisseEpargneExportGenerator.Csv(), "EUR", accountName: "Current");
        var report = store.Summaries.Report(new(2026, 1, 1), new(2026, 1, 31), Granularity.Month, "EUR", new ExchangeRates(store.Db));

        var text = await TextOf(ReportBuilder.Build(report, "dd MMMM yyyy", Made, new ReportBuilder.Options()));

        // Its own table, after the counted expenses: the debit first, then the purchases it does not hold.
        Assert.Matches("Deferred debit card.*Deferred expenses.*Gare Routiere", text);
        Assert.Matches("Tags.*Deferred expenses per category.*Deferred expenses per brand.*Deferred expenses per tag.*Income and expenses per day.*Deferred expenses per category, per day", text);
    }

    [Fact]
    public async Task Build_NoDeferredCard_SaysNothingOfIt()
    {
        var text = await TextOf(ReportBuilder.Build(March(), "dd MMMM yyyy", Made, new ReportBuilder.Options()));

        Assert.DoesNotContain("Deferred", text);
    }

    [Fact]
    public void Build_NoViewChosen_Throws() =>
        Assert.Throws<ArgumentException>(() => ReportBuilder.Build(March(), "dd MMMM yyyy", Made, new ReportBuilder.Options(), new ReportBuilder.Parts(false, false, false, false)));

    [Fact]
    public async Task Build_TransfersOfAccountsWithoutABalance_NamesThem()
    {
        var text = await TextOf(ReportBuilder.Build(March(), "DD month YYYY", Made, new ReportBuilder.Options(), new(Summary: false, Statements: false, Analytics: false, Transfers: true)));

        Assert.Contains("Balance not in the files, counted from 0", text);
        Assert.Contains("Chequing, Savings", text);
    }
}

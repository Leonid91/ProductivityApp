using ProductivityApp.Finance.IntegrationTests.Infrastructure;
using ProductivityApp.Finance.Model;
using ProductivityApp.Finance.Parsing;
using ProductivityApp.Finance.Services;
using Bank = ProductivityApp.Finance.Testing.CaisseEpargneSectionsGenerator;

namespace ProductivityApp.Finance.IntegrationTests.Services;

/// <summary>
/// The Caisse d'Epargne's statements of 2026 read through the import: operations in parts under bold titles, one column of
/// amounts with their sign apart, a summary of every account first, the account carried on from page to page. Read once for
/// the tests that only read it.
/// </summary>
public sealed class ImportServiceCaisseEpargneSectionsTests(ReadOnce read) : IClassFixture<ReadOnce>
{
    private static long AddCaisse(TestStore store) => store.AddBank("Caisse d'Epargne", BankingSystem.France, "EUR", "France");

    private Task<List<ImportDraft>> ReadAsync(string name, params Bank.Account[] accounts) =>
        read.GetAsync(name, store => store.ParseAllAsync(name + ".pdf", Bank.Pdf(accounts), AddCaisse(store)));

    private Task<List<ImportDraft>> CurrentAsync() => ReadAsync("current", Bank.Current);

    private Task<List<ImportDraft>> BothAsync() => ReadAsync("both", Bank.Current, Bank.Savings);

    [Fact]
    public async Task ParseAsync_OneAccountOverThreePages_IsOneStatementBalancedToTheCent()
    {
        var parse = Assert.Single(await CurrentAsync()).Parse;

        Assert.Equal((VerificationStatus.Verified, Bank.Current.Opening, Bank.Current.Closing, "EUR", "5678"),
            (parse.Status, parse.OpeningBalance, parse.ClosingBalance, parse.Currency, parse.Last4));
    }

    [Fact]
    public async Task ParseAsync_AmountsWithTheirSignApart_GivesEveryOperationItsDayAndSign()
    {
        var rows = (await CurrentAsync())[0].Parse.Rows;

        Assert.Equal(Bank.Current.Operations.Select(o => (o.Date, o.Amount)), rows.Select(r => (r.Date, r.Amount)));
    }

    [Fact]
    public async Task ParseAsync_PartsUnderBoldTitles_LeavesTheTitlesOutAndFollowsALabelToTheNextPage()
    {
        var rows = (await CurrentAsync())[0].Parse.Rows;

        Assert.Equal(Bank.Current.Operations.Select(o => string.Join(' ', o.Lines)), rows.Select(r => r.Label));
    }

    [Fact]
    public async Task ParseAsync_NoPeriodPrinted_TakesTheOneBetweenItsBalances()
    {
        var parse = (await CurrentAsync())[0].Parse;

        Assert.Equal((new DateOnly(2025, 3, 1), Bank.End), (parse.PeriodStart, parse.PeriodEnd));
    }

    [Fact]
    public async Task ParseAsync_CurrentAccountAndSavingsBook_GivesABalancedStatementEach()
    {
        var parses = (await BothAsync()).Select(d => d.Parse).ToList();

        Assert.Equal(
            [(VerificationStatus.Verified, AccountKind.Bank, "5678", 15, Bank.Current.Closing), (VerificationStatus.Verified, AccountKind.Savings, "4321", 1, Bank.Savings.Closing)],
            parses.Select(p => (p.Status, p.Kind, p.Last4!, p.Rows.Count, p.ClosingBalance!.Value)));
    }

    [Fact]
    public async Task ParseAsync_AccountOverdrawnAtTheEnd_ReadsItsNegativeBalance()
    {
        var parse = Assert.Single(await ReadAsync("overdrawn", Bank.Overdrawn)).Parse;

        Assert.Equal((VerificationStatus.Verified, 60.00m, -36.10m), (parse.Status, parse.OpeningBalance, parse.ClosingBalance));
    }

    [Fact]
    public async Task ParseAsync_CurrentAccountListedWithASavingsBook_IsNamedACurrentAccount()
    {
        var draft = Assert.Single(await read.GetAsync("listed", store => store.ParseAllAsync("listed.pdf", Bank.PdfListing(Bank.Current, Bank.Savings), AddCaisse(store))));

        Assert.Equal("Caisse d'Epargne account •••• 5678", ImportService.DefaultAccountName(draft.Parse, draft.ChosenBank));
    }

    [Fact]
    public async Task Choose_StatementNamingNoBank_NamesTheNewAccountAfterTheBankChosen()
    {
        var draft = (await CurrentAsync())[0];

        Assert.Equal("Caisse d'Epargne", draft.ChosenBank);
    }

    [Theory]
    [InlineData("VIR SEPA CARSAT", "salary")]
    [InlineData("VIR SEPA AGIRC", "salary")]
    [InlineData("CHEQUE N", "other")]
    [InlineData("* COTIS", "fees")]
    [InlineData("* REMB", "refunds")]
    [InlineData("CB BOULANGERIE", "restaurants")]
    [InlineData("CB PHIE", "health")]
    [InlineData("RETRAIT DAB", "cash")]
    [InlineData("ECH PRET", "bills")]
    [InlineData("PRLV EDF", "utilities")]
    [InlineData("PRLV BPCE", "insurance")]
    [InlineData("ACHAT EXEMPLE", "investments")]
    public async Task ParseAsync_FrenchWording_CountsEachOperationForWhatItIs(string start, string category)
    {
        var row = (await CurrentAsync())[0].Rows.First(r => r.Label.StartsWith(start, StringComparison.Ordinal));

        Assert.Equal(category, row.CategoryId);
    }

    [Fact]
    public async Task Commit_OnlyTheCurrentAccount_CountsTheTransferToTheSavingsBookNeitherSpentNorEarned()
    {
        using var store = new TestStore();
        var caisse = AddCaisse(store);
        store.CommitAll(await store.ParseAllAsync("releve.pdf", Bank.Pdf(Bank.Current), caisse), caisse);

        var summary = store.Summarize(new(2025, 3, 1), Bank.End, currency: "EUR");

        Assert.Equal((2543.75m, 730.97m), (summary.Earnings, summary.Expenses));
    }

    [Fact]
    public async Task Commit_BothAccounts_PairsTheTransferToTheSavingsBookAndCountsItNeitherSpentNorEarned()
    {
        using var store = new TestStore();
        var caisse = AddCaisse(store);
        store.CommitAll(await store.ParseAllAsync("releve.pdf", Bank.Pdf(Bank.Current, Bank.Savings), caisse), caisse);

        var summary = store.Summarize(new(2025, 3, 1), Bank.End, currency: "EUR");

        // Earned: the two pensions, the refund; spent: everything else but the transfers, the fund and February's purchases.
        Assert.Equal((2543.75m, 730.97m), (summary.Earnings, summary.Expenses));
    }
}

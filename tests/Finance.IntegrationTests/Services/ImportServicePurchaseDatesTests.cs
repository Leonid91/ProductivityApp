using ProductivityApp.Finance.IntegrationTests.Infrastructure;
using ProductivityApp.Finance.Model;
using ProductivityApp.Finance.Services;
using Bank = ProductivityApp.Finance.Testing.CaisseEpargneSectionsGenerator;

namespace ProductivityApp.Finance.IntegrationTests.Services;

/// <summary>A French statement whose deferred debit card is settled on one day: each purchase on its own day.</summary>
public sealed class ImportServicePurchaseDatesTests : IDisposable
{
    private static readonly DateOnly Debit = Bank.Current.Operations.Single(o => o.Lines[0].StartsWith("CB BOULANGERIE", StringComparison.Ordinal)).Date;

    private readonly TestStore _store = new();
    private readonly long _caisse;

    public ImportServicePurchaseDatesTests() => _caisse = _store.AddBank("Caisse d'Epargne", BankingSystem.France, "EUR", "France");

    public void Dispose() => _store.Dispose();

    private async Task<Account> ImportedAsync()
    {
        _store.CommitAll(await _store.ParseAllAsync("releve.pdf", Bank.Pdf(Bank.Current), _caisse), _caisse);
        return _store.Db.Accounts().Single();
    }

    private Transaction Stored(string label) => _store.Db.AllTransactions().Single(t => t.RawLabel.StartsWith(label, StringComparison.Ordinal));

    [Fact]
    public async Task ParseAsync_PurchasesOfADeferredCard_AreDatedTheDayInTheirLabel()
    {
        var draft = Assert.Single(await _store.ParseAllAsync("releve.pdf", Bank.Pdf(Bank.Current), _caisse));

        var days = draft.Rows.Where(r => r.Label.StartsWith("CB ", StringComparison.Ordinal)).Select(r => (r.Date, r.Booked));
        Assert.Equal([(new(2025, 2, 3), Debit), (new(2025, 2, 8), Debit), (new DateOnly(2025, 2, 13), Debit)], days);
    }

    [Fact]
    public async Task ParseAsync_PurchasesOfADeferredCard_SaysTheCardIsDeferred()
    {
        var draft = Assert.Single(await _store.ParseAllAsync("releve.pdf", Bank.Pdf(Bank.Current), _caisse));

        Assert.True(draft.DeferredCard);
    }

    [Fact]
    public async Task Commit_PurchasesOfADeferredCard_MakesItACurrentAccountWithADeferredCard()
    {
        var account = await ImportedAsync();

        Assert.Equal(AccountKind.DeferredBank, account.Kind);
    }

    [Fact]
    public async Task Commit_PurchasesOfADeferredCard_CountsEachInItsOwnMonth()
    {
        await ImportedAsync();

        var february = _store.Summarize(new(2025, 2, 1), new(2025, 2, 28), currency: "EUR");

        Assert.Equal(1086.40m, february.Expenses);
    }

    [Fact]
    public async Task Commit_PensionsReceived_AreTheSalaryOfTheMonth()
    {
        await ImportedAsync();

        var march = _store.Summarize(new(2025, 3, 1), Bank.End, currency: "EUR");

        Assert.Equal(1320.45m + 1215.10m, march.Transactions.Where(t => t.CategoryId == "salary").Sum(t => t.Amount));
    }

    [Fact]
    public async Task ParseAsync_SameStatementAgain_FindsEveryOperationAlreadyThere()
    {
        var account = await ImportedAsync();
        var again = await _store.Imports.ParseAsync("releve-2.pdf", Bank.Pdf(Bank.Current), TestContext.Current.CancellationToken);

        var draft = _store.Imports.Choose(again.Id, account.Id, null, null);

        Assert.All(draft.Rows, r => Assert.True(r.Duplicate, r.Label));
    }

    [Fact]
    public async Task ReapplyRules_PurchasesImportedOnTheDayOfTheDebit_AreDatedAgain()
    {
        await ImportedAsync();
        var purchase = Stored("CB CARREFOUR");
        purchase.Date = Debit;
        purchase.Booked = null;
        _store.Db.UpdateTransaction(purchase);

        _store.Transactions.ReapplyRules();

        Assert.Equal((new DateOnly(2025, 2, 8), Debit), (Stored("CB CARREFOUR").Date, Stored("CB CARREFOUR").BookedDay));
    }

    [Fact]
    public async Task ReapplyRules_PurchaseDatedByHand_KeepsThePersonsDate()
    {
        await ImportedAsync();
        var purchase = Stored("CB CARREFOUR");
        purchase.Date = new(2025, 2, 20);
        _store.Db.UpdateTransaction(purchase);

        _store.Transactions.ReapplyRules();

        Assert.Equal(new(2025, 2, 20), Stored("CB CARREFOUR").Date);
    }

    [Fact]
    public async Task Compute_PurchasesBeforeTheStatement_LeaveTheBalanceTheBankPrinted()
    {
        var account = await ImportedAsync();

        var held = MoneyHeld.Compute([account], _store.Db.Statements(), _store.Db.AllTransactions(), "EUR", Bank.End, (amount, _, _, _) => amount);

        Assert.Equal(Bank.Current.Closing, Assert.Single(held.Accounts).Balance);
    }
}

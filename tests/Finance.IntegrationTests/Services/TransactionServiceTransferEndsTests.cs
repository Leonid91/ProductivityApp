using System.Text;
using ProductivityApp.Finance.IntegrationTests.Infrastructure;
using ProductivityApp.Finance.Model;
using ProductivityApp.Finance.Services;

namespace ProductivityApp.Finance.IntegrationTests.Services;

/// <summary>The accounts a transfer goes from and to, chosen by the person: between an imported account and accounts kept by hand.</summary>
public sealed class TransactionServiceTransferEndsTests : IDisposable
{
    private readonly TestStore _store = new();
    private readonly long _savings;
    private readonly long _travel;

    public TransactionServiceTransferEndsTests()
    {
        _savings = _store.AddAccountAt(_store.AddBank("Northwind Bank", currency: "EUR"), "Holiday savings", "EUR");
        _travel = _store.AddAccountAt(_store.AddBank("Contoso Bank", currency: "USD"), "Travel", "USD");
    }

    public void Dispose() => _store.Dispose();

    private static byte[] Csv(params string[] lines) => Encoding.UTF8.GetBytes("Date,Description,Amount\n" + string.Join('\n', lines) + "\n");

    /// <summary>An imported account with a transfer of 30 whose other half no file holds; gives the account.</summary>
    private async Task<long> ImportCurrentAsync() =>
        (await _store.ImportAsync("march.csv", Csv("2026-03-02,GROCERY STORE,-12.40", "2026-03-10,TRANSFER BETWEEN ACCOUNTS,-30.00"), "EUR", accountName: "Current")).AccountId;

    private Transaction Line() => _store.Db.AllTransactions().Single(t => t.Amount == -30m && t.RawLabel.Length > 0);

    private List<Transaction> Of(long account) => [.. _store.Db.AllTransactions().Where(t => t.AccountId == account)];

    private MovementView Movement() => Assert.Single(_store.Summarize(new(2026, 3, 1), new(2026, 3, 31), currency: "EUR").Movements);

    private MoneyHeldReport Held() => MoneyHeld.Compute(_store.Db.Accounts(), _store.Db.Statements(), _store.Db.AllTransactions(), "EUR", new(2026, 3, 31), (amount, _, _, _) => amount);

    private static TransactionInput Input(decimal amount, TransferEnds ends) => new("2026-03-12", amount, "Transfer between accounts", Categories.Transfers, null, null, Ends: ends);

    [Fact]
    public async Task SetEnds_ImportedLineToAnAccountKeptByHand_StaysInsideTheApp()
    {
        var current = await ImportCurrentAsync();

        _store.Transactions.SetEnds(Line().Id, new(current, _savings));

        var m = Movement();
        Assert.Equal((current, _savings, false, false, 30m), (m.FromAccount, m.ToAccount, m.FromOutside, m.ToOutside, m.Amount));
        Assert.Equal("Northwind Bank", m.ToBank);
    }

    [Fact]
    public async Task SetEnds_ImportedLineToAnAccountKeptByHand_PutsTheMoneyThere()
    {
        var current = await ImportCurrentAsync();

        _store.Transactions.SetEnds(Line().Id, new(current, _savings));

        Assert.Equal(30m, Held().Accounts.Single(a => a.Id == _savings).Balance);
        Assert.Equal(-42.40m, Held().Accounts.Single(a => a.Id == current).Balance);
    }

    [Fact]
    public async Task Create_TransferFromAnImportedAccountToOneKeptByHand_StaysInsideTheApp()
    {
        var current = await ImportCurrentAsync();
        _store.Transactions.Delete(Line().Id);

        _store.Transactions.Create(Input(30m, new(current, _savings)));

        var m = Movement();
        Assert.Equal((current, _savings, false, false), (m.FromAccount, m.ToAccount, m.FromOutside, m.ToOutside));
        Assert.Equal(30m, Assert.Single(Of(_savings)).Amount);
    }

    [Fact]
    public void Create_TransferFromOutsideTheApp_ArrivesInTheAccount()
    {
        _store.Transactions.Create(Input(30m, new(null, _savings)));

        var m = Movement();
        Assert.Equal((null, _savings, true, false), (m.FromAccount, m.ToAccount, m.FromOutside, m.ToOutside));
        Assert.Equal(30m, Assert.Single(Of(_savings)).Amount);
    }

    [Fact]
    public async Task SetEnds_ToAnotherAccount_LeavesNothingInTheFirst()
    {
        var current = await ImportCurrentAsync();
        var other = _store.AddAccount("Other", "EUR");
        _store.Transactions.SetEnds(Line().Id, new(current, _savings));

        _store.Transactions.SetEnds(Line().Id, new(current, other));

        Assert.Empty(Of(_savings));
        Assert.Equal(30m, Assert.Single(Of(other)).Amount);
    }

    [Fact]
    public async Task SetEnds_ToOutsideTheApp_TakesTheOtherHalfAway()
    {
        var current = await ImportCurrentAsync();
        _store.Transactions.SetEnds(Line().Id, new(current, _savings));

        _store.Transactions.SetEnds(Line().Id, new(current, null));

        Assert.True(Movement().ToOutside);
        Assert.Empty(Of(_savings));
    }

    [Fact]
    public async Task SetEnds_SidesPairedByTheApp_ToOutside_PairsThemNoMore()
    {
        var current = await ImportCurrentAsync();
        await _store.ImportIntoAsync(_savings, "savings.csv", Csv("2026-03-11,TRANSFER BETWEEN ACCOUNTS,30.00", "2026-03-20,TRANSFER BETWEEN ACCOUNTS,75.00"), "EUR");
        Assert.NotNull(Line().LinkedId);

        _store.Transactions.SetEnds(Line().Id, new(current, null));
        _store.Transactions.ReapplyRules();

        Assert.Null(Line().LinkedId);
    }

    [Fact]
    public async Task SetEnds_TheirSwap_TurnsTheTransferAround()
    {
        var current = await ImportCurrentAsync();
        var line = Line().Id;

        _store.Transactions.SetEnds(line, new(_savings, current));

        Assert.Equal((_savings, current), (Movement().FromAccount, Movement().ToAccount));
        Assert.Equal(30m, _store.Db.GetTransaction(line)!.Amount);
    }

    [Fact]
    public async Task Commit_FileWithTheRealLineOfTheOtherAccount_ReplacesTheHalfMade()
    {
        var current = await ImportCurrentAsync();
        _store.Transactions.SetEnds(Line().Id, new(current, _savings));

        await _store.ImportIntoAsync(_savings, "savings.csv", Csv("2026-03-11,TRANSFER BETWEEN ACCOUNTS,30.00", "2026-03-20,INTEREST PAID,1.25"), "EUR");

        Assert.All(Of(_savings), t => Assert.Null(t.MadeFor));
        Assert.Equal(Of(_savings).Single(t => t.Amount == 30m).Id, Line().LinkedId);
        Assert.Equal(_savings, Movement().ToAccount);
    }

    [Fact]
    public async Task Update_AmountAndDayOfTheHalfMade_ChangeTheTransfer()
    {
        var current = await ImportCurrentAsync();
        _store.Transactions.Create(Input(50m, new(current, _savings)));
        var half = Assert.Single(Of(_savings));

        _store.Transactions.Update(half.Id, new TransactionInput("2026-03-15", 65m, half.Brand, half.CategoryId, half.AccountId, null));

        Assert.Equal((65m, new DateOnly(2026, 3, 15)), (Of(_savings).Single().Amount, Of(_savings).Single().Date));
        Assert.Contains(Of(current), t => t.Amount == -65m && t.Date == new DateOnly(2026, 3, 15));
    }

    [Fact]
    public async Task Delete_Transfer_DeletesBothSides()
    {
        var current = await ImportCurrentAsync();
        _store.Transactions.SetEnds(Line().Id, new(current, _savings));

        _store.Transactions.Delete(Assert.Single(Of(_savings)).Id);

        Assert.Empty(Of(_savings));
        Assert.DoesNotContain(Of(current), t => t.Amount == -30m);
    }

    [Fact]
    public async Task SetCategory_TransferMadeAnExpense_TakesTheOtherHalfAway()
    {
        var current = await ImportCurrentAsync();
        _store.Transactions.SetEnds(Line().Id, new(current, _savings));

        _store.Transactions.SetCategory(Line().Id, "gifts", allOfBrand: false);

        Assert.Empty(Of(_savings));
    }

    [Fact]
    public async Task DeleteAccount_OtherSideOfATransfer_MakesItGoOutside()
    {
        var current = await ImportCurrentAsync();
        _store.Transactions.SetEnds(Line().Id, new(current, _savings));

        _store.Db.DeleteAccount(_savings);
        _store.Transactions.ReapplyRules();

        Assert.True(Movement().ToOutside);
        Assert.Null(Line().OtherAccount);
    }

    [Fact]
    public async Task SetEnds_AccountInAnotherCurrency_ReceivesTheAmountTyped()
    {
        var current = await ImportCurrentAsync();

        _store.Transactions.SetEnds(Line().Id, new(current, null));
        _store.Transactions.Update(Line().Id, Input(30m, new(current, _travel, 33.10m)));

        var half = Assert.Single(Of(_travel));
        Assert.Equal((33.10m, "USD"), (half.Amount, half.Currency));
        Assert.Equal((30m, 33.10m), (_store.Transactions.Transfer(half.Id).Amount, _store.Transactions.Transfer(half.Id).Received));
    }

    [Fact]
    public async Task SetEnds_AccountInAnotherCurrency_ConvertsAtTheRateOfTheDay()
    {
        var current = await ImportCurrentAsync();
        _store.Transactions.Convert = (amount, _, _, _) => amount * 1.1m;

        _store.Transactions.SetEnds(Line().Id, new(current, _travel));

        Assert.Equal(33m, Assert.Single(Of(_travel)).Amount);
    }

    [Fact]
    public async Task SetEnds_AccountInAnotherCurrencyWithoutARate_AsksForTheAmount()
    {
        var current = await ImportCurrentAsync();

        var error = Assert.Throws<ArgumentException>(() => _store.Transactions.SetEnds(Line().Id, new(current, _travel)));

        Assert.StartsWith("Enter the amount received in USD", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SetEnds_OneAccountTwice_IsRefused()
    {
        var current = await ImportCurrentAsync();

        Assert.Throws<ArgumentException>(() => _store.Transactions.SetEnds(Line().Id, new(current, current)));
    }

    [Fact]
    public async Task SetEnds_OutsideTwice_IsRefused()
    {
        await ImportCurrentAsync();

        Assert.Throws<ArgumentException>(() => _store.Transactions.SetEnds(Line().Id, new(null, null)));
    }

    [Fact]
    public async Task Update_SidesLeftAsShown_GoesOnLookingForTheOtherHalf()
    {
        var current = await ImportCurrentAsync();
        _store.Transactions.Update(Line().Id, new TransactionInput("2026-03-10", 30m, "To my savings", Categories.Transfers, null, null, Ends: new(current, null)));

        await _store.ImportIntoAsync(_savings, "savings.csv", Csv("2026-03-11,TRANSFER BETWEEN ACCOUNTS,30.00", "2026-03-20,INTEREST PAID,1.25"), "EUR");

        Assert.Equal(_savings, Movement().ToAccount);
    }

    [Fact]
    public async Task SetEnds_CardPaymentToOutside_IsNotShownOnTheOnlyCard()
    {
        _store.AddAccount("Card", "EUR", AccountKind.CreditCard);
        var current = await ImportCurrentAsync();
        _store.Transactions.SetCategory(Line().Id, Categories.CardPayments, allOfBrand: false);
        Assert.False(Movement().ToOutside);

        _store.Transactions.SetEnds(Line().Id, new(current, null));

        Assert.True(Movement().ToOutside);
    }

    [Fact]
    public async Task SameOnDay_TransferWordedByTheBank_IsFoundWhateverItsName()
    {
        var current = await ImportCurrentAsync();

        Assert.Equal(1, _store.Transactions.SameOnDay("2026-03-10", -30m, "Holidays", current, null, transfer: true));
    }

    [Fact]
    public async Task SetOperationTags_HalfMade_TagsTheTransfer()
    {
        var current = await ImportCurrentAsync();
        _store.Transactions.SetEnds(Line().Id, new(current, _savings));
        var tag = _store.Db.AddTag("Holidays", null);

        new TagService(_store.Db).SetOperationTags(Assert.Single(Of(_savings)).Id, [tag]);

        Assert.Equal([tag], SummaryService.View(Line(), _store.Db.TagIndex()).OwnTags!);
    }
}

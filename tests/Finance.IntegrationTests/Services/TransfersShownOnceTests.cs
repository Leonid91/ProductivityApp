using System.Text;
using ProductivityApp.Finance.IntegrationTests.Infrastructure;
using ProductivityApp.Finance.Model;
using ProductivityApp.Finance.Services;

namespace ProductivityApp.Finance.IntegrationTests.Services;

/// <summary>One transfer is one movement, however it reached the app: read in a statement, entered by hand, or both.</summary>
public sealed class TransfersShownOnceTests : IDisposable
{
    private readonly TestStore _store = new();
    private readonly long _bank;
    private readonly long _savings;

    public TransfersShownOnceTests()
    {
        _bank = _store.AddBank("Northwind Bank", BankingSystem.France, "EUR", "France");
        _savings = _store.AddAccountAt(_bank, "Livret 1", "EUR", AccountKind.Savings);
    }

    public void Dispose() => _store.Dispose();

    /// <summary>An imported account whose statement goes from 1 to 28 March and holds <paramref name="lines"/>; gives the account.</summary>
    private async Task<long> ImportAsync(params string[] lines) =>
        (await _store.ImportAtAsync(_bank, "march.csv", Encoding.UTF8.GetBytes("Date;Libelle;Montant\n01/03/2026;BOULANGERIE;-2,10\n" + string.Join('\n', lines) + "\n28/03/2026;BOULANGERIE;-3,20\n"), "EUR", accountName: "Current")).AccountId;

    private PeriodSummary March() => _store.Summarize(new(2026, 3, 1), new(2026, 3, 31), currency: "EUR");

    private void Enter(string day, long? from, long? to, string name = "Transfer between accounts") =>
        _store.Transactions.Create(new TransactionInput(day, 1500m, name, Categories.Transfers, null, "by hand", Ends: new(from, to)));

    private decimal Balance(long account) => _store.Db.AllTransactions().Where(t => t.AccountId == account).Sum(t => t.Amount);

    private const string ToSavings = "10/03/2026;VIREMENT VERS LIVRET;-1500,00";

    [Theory]
    [InlineData("2026-03-10")]
    [InlineData("2026-03-09")]
    [InlineData("2026-03-14")]
    public async Task Create_TransferTheStatementAlreadyHolds_IsThatLine(string day)
    {
        var current = await ImportAsync(ToSavings);

        Enter(day, current, _savings);

        var m = Assert.Single(March().Movements);
        Assert.Equal((current, _savings, 1500m, "2026-03-10"), (m.FromAccount, m.ToAccount, m.Amount, m.Date));
        Assert.Equal((-1505.30m, 1500m), (Balance(current), Balance(_savings)));
    }

    [Fact]
    public async Task Create_TransferTheStatementAlreadyHolds_KeepsTheNameAndTheNoteGiven()
    {
        var current = await ImportAsync(ToSavings);

        Enter("2026-03-10", current, _savings, "Rainy days");

        var line = _store.Db.AllTransactions().Single(t => t.AccountId == current && t.Amount == -1500m);
        Assert.Equal(("Rainy days", "by hand", "VIREMENT VERS LIVRET"), (line.Brand, line.Note, line.RawLabel));
    }

    [Fact]
    public async Task Create_TransferReceivedFromOutside_IsTheOtherHalfOfTheStatementsLine()
    {
        var current = await ImportAsync(ToSavings);

        Enter("2026-03-11", null, _savings);

        var m = Assert.Single(March().Movements);
        Assert.Equal((current, _savings, false, false), (m.FromAccount, m.ToAccount, m.FromOutside, m.ToOutside));
    }

    [Fact]
    public async Task Create_BothSidesEnteredApart_AreTheStatementsLineAndItsOtherHalf()
    {
        var current = await ImportAsync(ToSavings);

        Enter("2026-03-10", current, null);
        Enter("2026-03-10", null, _savings);

        Assert.Equal((current, _savings), (Assert.Single(March().Movements).FromAccount, March().Movements[0].ToAccount));
        Assert.Equal(1500m, Balance(_savings));
    }

    [Fact]
    public async Task SetEnds_LineToAnAccountWhereTheMoneyWasEntered_MakesNoSecondArrival()
    {
        var current = await ImportAsync(ToSavings);
        Enter("2026-03-11", null, _savings);

        _store.Transactions.SetEnds(_store.Db.AllTransactions().Single(t => t.RawLabel == "VIREMENT VERS LIVRET").Id, new(current, _savings));

        Assert.Single(March().Movements);
        Assert.Equal(1500m, Balance(_savings));
    }

    [Fact]
    public async Task Import_StatementHoldingATransferEnteredBefore_LeavesOne()
    {
        var current = await ImportAsync();
        Enter("2026-04-02", current, _savings);

        await _store.ImportIntoAsync(current, "april.csv", Encoding.UTF8.GetBytes("Date;Libelle;Montant\n01/04/2026;BOULANGERIE;-2,10\n03/04/2026;VIREMENT VERS LIVRET;-1500,00\n28/04/2026;BOULANGERIE;-3,20\n"), "EUR");

        var m = Assert.Single(_store.Summarize(new(2026, 4, 1), new(2026, 4, 30), currency: "EUR").Movements);
        Assert.Equal((_savings, 1500m), (m.ToAccount, Balance(_savings)));
    }

    [Fact]
    public async Task Create_TransferAfterTheStatement_IsAnotherOne()
    {
        var current = await ImportAsync("27/03/2026;VIREMENT VERS LIVRET;-1500,00");

        Enter("2026-03-31", current, _savings);

        Assert.Equal(2, March().Movements.Count);
    }

    [Fact]
    public async Task Create_TransferToAnotherAccountThanTheLines_IsAnotherOne()
    {
        var current = await ImportAsync(ToSavings);
        var second = _store.AddAccountAt(_bank, "Livret 2", "EUR", AccountKind.Savings);
        _store.Transactions.SetEnds(_store.Db.AllTransactions().Single(t => t.Amount == -1500m).Id, new(current, _savings));

        Enter("2026-03-10", current, second);

        Assert.Equal([_savings, second], March().Movements.Select(m => m.ToAccount!.Value).Order());
    }

    [Theory]
    [InlineData("VIREMENT VERS COMPTE COURANT", "VIREMENT VERS COMPTE COURANT")]
    [InlineData("VIR SEPA EMIS VERS COMPTE JOINT", "VIREMENT RECU DE COMPTE JOINT")]
    public async Task Import_FileHoldingTwoAccounts_ShowsATransferBetweenThemOnce(string sent, string received)
    {
        var current = await ImportAsync($"10/03/2026;{sent};-1000,00", $"10/03/2026;{received};1000,00");

        var march = March();

        var m = Assert.Single(march.Movements);
        Assert.Equal((current, current, false, false, 1000m), (m.FromAccount, m.ToAccount, m.FromOutside, m.ToOutside, m.Amount));
        Assert.Empty(march.Flows);
    }

    [Theory]
    [InlineData("10/03/2026;VIREMENT VERS COMPTE JOINT;-1000,00", "10/03/2026;VIREMENT DE CABINET EXEMPLE;1000,00")]
    [InlineData("10/03/2026;VIREMENT VERS COMPTE JOINT;-1000,00", "12/03/2026;VIREMENT DE COMPTE JOINT;1000,00")]
    [InlineData("10/03/2026;VIREMENT VERS COMPTE JOINT;-1000,00", "10/03/2026;VIREMENT DE COMPTE JOINT;1000,01")]
    public async Task Import_TwoTransfersOfOneAccount_StayTwo(string sent, string received)
    {
        await ImportAsync(sent, received);

        Assert.DoesNotContain(March().Movements, m => m.FromAccount == m.ToAccount);
    }

    [Fact]
    public async Task Update_AmountOfATransferInsideOneAccount_ChangesBothItsLines()
    {
        var current = await ImportAsync("10/03/2026;VIREMENT VERS COMPTE JOINT;-1000,00", "10/03/2026;VIREMENT VERS COMPTE JOINT;1000,00");
        var m = March().Movements[0];

        _store.Transactions.Update(m.EditId, new TransactionInput("2026-03-11", -900m, m.Label, m.CategoryId, current, null));

        Assert.Equal((900m, "2026-03-11"), (Assert.Single(March().Movements).Amount, March().Movements[0].Date));
    }

    [Fact]
    public async Task SetEnds_TransferInsideOneAccountComingFromAnother_KeepsTheLineReceived()
    {
        var current = await ImportAsync("10/03/2026;VIREMENT VERS COMPTE JOINT;-1000,00", "10/03/2026;VIREMENT VERS COMPTE JOINT;1000,00");

        _store.Transactions.SetEnds(March().Movements[0].EditId, new(_savings, current));

        Assert.Contains(March().Movements, m => (m.FromAccount, m.ToAccount, m.Amount) == (_savings, current, 1000m));
        Assert.Equal(-1000m, Balance(_savings));
    }

    [Fact]
    public async Task ReapplyRules_AgainAndAgain_AddsNothing()
    {
        var current = await ImportAsync(ToSavings);
        Enter("2026-03-10", current, _savings);
        var before = _store.Db.AllTransactions().Count;

        _store.Transactions.ReapplyRules();
        _store.Transactions.ReapplyRules();

        Assert.Equal(before, _store.Db.AllTransactions().Count);
    }

    [Fact]
    public async Task Summarize_DayWithSeveralTransfers_MovesEachOnce()
    {
        await ImportAsync("10/03/2026;VIREMENT VERS COMPTE JOINT;-1000,00", "10/03/2026;VIREMENT VERS COMPTE JOINT;1000,00", "10/03/2026;VIREMENT DE CABINET EXEMPLE;200,00", ToSavings);
        Enter("2026-03-11", null, _savings);

        Assert.Equal((2700m, 0m), (March().Series[9].Moved, March().Series[10].Moved));
    }

    [Fact]
    public async Task Once_TransferBetweenTwoListedAccounts_IsTheMoneyThatLeft()
    {
        var current = await ImportAsync(ToSavings);
        Enter("2026-03-10", current, _savings);

        var listed = Movements.Once(March().Transactions);

        Assert.Equal([-1500m], listed.Where(t => Math.Abs(t.Amount) == 1500m).Select(t => t.Amount));
    }
}

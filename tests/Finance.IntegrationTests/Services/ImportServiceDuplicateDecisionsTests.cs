using System.Text;
using ProductivityApp.Finance.IntegrationTests.Infrastructure;
using ProductivityApp.Finance.Model;
using ProductivityApp.Finance.Services;

namespace ProductivityApp.Finance.IntegrationTests.Services;

/// <summary>The lines of a file the account already has, or may have: shown with the operation they are like, and decided by the person.</summary>
public sealed class ImportServiceDuplicateDecisionsTests : IDisposable
{
    private readonly TestStore _store = new();

    public void Dispose() => _store.Dispose();

    private static byte[] Csv(params string[] lines) => Encoding.UTF8.GetBytes("Date,Description,Amount\n" + string.Join('\n', lines) + "\n");

    /// <summary>An account holding the first file: a grocery, a coffee and a rent.</summary>
    private async Task<long> FirstFileAsync() =>
        (await _store.ImportAsync("october.csv", Csv("2026-10-05,GROCERY STORE,-52.10", "2026-10-06,COFFEE CORNER,-4.75", "2026-10-07,RENT PAYMENT,-900.00"))).AccountId;

    /// <summary>A second file read for that account, before it is saved.</summary>
    private async Task<ImportDraft> ReadAsync(long account, params string[] lines)
    {
        var draft = await _store.Imports.ParseAsync("november.csv", Csv(lines), TestContext.Current.CancellationToken);
        return _store.Imports.Choose(draft.Id, account, null);
    }

    private CommitResult Commit(ImportDraft draft, long account, params DraftEdit[] edits) =>
        _store.Imports.Commit(new CommitRequest(draft.Id, account, null, "CAD", null, [.. edits]));

    private int Count(decimal amount) => _store.Db.AllTransactions().Count(t => t.Amount == amount);

    [Fact]
    public async Task Choose_LineOfTheFirstFile_IsADuplicateShownWithItsOperation()
    {
        var account = await FirstFileAsync();

        var draft = await ReadAsync(account, "2026-10-06,COFFEE CORNER,-4.75", "2026-10-09,BOOKSHOP,-20.00");

        Assert.Equal([true, false], draft.Rows.Select(r => r.Duplicate));
        Assert.Equal((new DateOnly(2026, 10, 6), "COFFEE CORNER", "october.csv"), (draft.Rows[0].Same!.Date, draft.Rows[0].Same!.Label, draft.Rows[0].Same!.FileName));
        Assert.Null(draft.Rows[1].Same);
    }

    [Fact]
    public async Task Commit_DuplicateKeptByThePerson_IsImported()
    {
        var account = await FirstFileAsync();
        var draft = await ReadAsync(account, "2026-10-06,COFFEE CORNER,-4.75", "2026-10-09,BOOKSHOP,-20.00");

        var result = Commit(draft, account, new DraftEdit(0, null, null, Include: true));

        Assert.Equal((2, 0), (result.Added, result.SkippedDuplicates));
        Assert.Equal(2, Count(-4.75m));
    }

    [Fact]
    public async Task Commit_DuplicateWithoutADecision_IsLeftOut()
    {
        var account = await FirstFileAsync();
        var draft = await ReadAsync(account, "2026-10-06,COFFEE CORNER,-4.75", "2026-10-09,BOOKSHOP,-20.00");

        var result = Commit(draft, account, new DraftEdit(0, "Another name", null));

        Assert.Equal((1, 1), (result.Added, result.SkippedDuplicates));
        Assert.Equal(1, Count(-4.75m));
    }

    [Fact]
    public async Task Commit_DuplicateKeptThenTheSameLinesAgain_FindsBoth()
    {
        var account = await FirstFileAsync();
        Commit(await ReadAsync(account, "2026-10-06,COFFEE CORNER,-4.75", "2026-10-09,BOOKSHOP,-20.00"), account, new DraftEdit(0, null, null, Include: true));

        var again = await ReadAsync(account, "2026-10-06,COFFEE CORNER,-4.75", "2026-10-06,COFFEE CORNER,-4.75", "2026-10-06,COFFEE CORNER,-4.75");

        Assert.Equal([true, true, false], again.Rows.Select(r => r.Duplicate));
    }

    [Fact]
    public async Task Choose_SameDayAndAmountUnderAnotherWording_IsShownButKept()
    {
        var account = await FirstFileAsync();

        var draft = await ReadAsync(account, "2026-10-07,WIRE TO LANDLORD,-900.00", "2026-10-09,BOOKSHOP,-20.00");

        Assert.False(draft.Rows[0].Duplicate);
        Assert.Equal("RENT PAYMENT", draft.Rows[0].Same!.Label);
    }

    [Fact]
    public async Task Commit_LikelyLineSaidToBeADuplicate_IsLeftOut()
    {
        var account = await FirstFileAsync();
        var draft = await ReadAsync(account, "2026-10-07,WIRE TO LANDLORD,-900.00", "2026-10-09,BOOKSHOP,-20.00");

        var result = Commit(draft, account, new DraftEdit(0, null, null, Include: false));

        Assert.Equal((1, 1), (result.Added, result.SkippedDuplicates));
        Assert.Equal(1, Count(-900m));
    }

    [Fact]
    public async Task Choose_SameShopJustAfterTheFirstFile_IsShownButKept()
    {
        var account = await FirstFileAsync();
        Commit(await ReadAsync(account, "2026-10-08,PARKING,-3.00"), account);

        var draft = await ReadAsync(account, "2026-10-10,PARKING,-3.00", "2026-10-12,BOOKSHOP,-20.00");

        Assert.False(draft.Rows[0].Duplicate);
        Assert.Equal(new DateOnly(2026, 10, 8), draft.Rows[0].Same!.Date);
    }

    [Fact]
    public async Task Choose_OperationEnteredByHand_IsShownWithNoFile()
    {
        var account = await FirstFileAsync();
        _store.Enter(account, "2026-10-08", -20m, "Books", "shopping");

        var draft = await ReadAsync(account, "2026-10-09,BOOKSHOP,-20.00");

        Assert.False(draft.Rows[0].Duplicate);
        Assert.Equal(("Books", null), (draft.Rows[0].Same!.Label, draft.Rows[0].Same!.FileName));
    }

    [Fact]
    public async Task Choose_OtherAmountOrFartherDay_IsNotShown()
    {
        var account = await FirstFileAsync();

        var draft = await ReadAsync(account, "2026-10-06,COFFEE CORNER,-4.80", "2026-10-20,COFFEE CORNER,-4.75");

        Assert.All(draft.Rows, r => Assert.Null(r.Same));
    }

    [Fact]
    public async Task Choose_HalfOfATransferMadeByTheApp_IsNotShown()
    {
        var account = await FirstFileAsync();
        var savings = _store.AddAccount("By hand");
        _store.Transactions.Create(new TransactionInput("2026-10-09", 60m, "Transfer", Categories.Transfers, null, null, Ends: new(account, savings)));

        var draft = await ReadAsync(savings, "2026-10-09,TRANSFER RECEIVED,60.00");

        Assert.Null(draft.Rows[0].Same);
    }

    [Fact]
    public async Task Choose_AnotherAccount_ShowsNothingOfTheFirst()
    {
        await FirstFileAsync();
        var other = _store.AddAccount("Other");

        var draft = await ReadAsync(other, "2026-10-06,COFFEE CORNER,-4.75");

        Assert.Null(draft.Rows[0].Same);
    }
}

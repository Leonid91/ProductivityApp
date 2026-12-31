using System.Globalization;
using ProductivityApp.Finance.Model;
using ProductivityApp.Finance.Services;

namespace ProductivityApp.Finance.UnitTests.Services;

/// <summary>The balance of an account at the end of any day, from the balances its statements give.</summary>
public sealed class AccountBalancesTests
{
    private static DateOnly Day(string day) => DateOnly.Parse(day, CultureInfo.InvariantCulture);

    private static readonly Account Chequing = new() { Id = 1, Name = "Chequing" };

    private static Transaction Op(string day, decimal amount, long? statement = 1, string? booked = null) =>
        new() { AccountId = 1, StatementId = statement, Date = Day(day), Booked = booked is null ? null : Day(booked), Amount = amount };

    private static StatementRecord Statement(string start, string end, decimal? opening = null, decimal? closing = null, string? closingDay = null, long id = 1) =>
        new()
        {
            Id = id, AccountId = 1, PeriodStart = Day(start), PeriodEnd = Day(end), OpeningBalance = opening, ClosingBalance = closing,
            ClosingDay = closingDay is null ? null : Day(closingDay), Method = "CSV", Verified = true,
        };

    private static AccountBalances Of(StatementRecord[] statements, params Transaction[] operations) => new([Chequing], statements, operations);

    [Theory]
    [InlineData("2026-02-28", 1000)]
    [InlineData("2026-03-09", 1000)]
    [InlineData("2026-03-10", 960)]
    [InlineData("2026-03-20", 1160)]
    [InlineData("2026-04-02", 1060)]
    [InlineData("2027-01-01", 1060)]
    public void At_AnyDay_IsTheBalanceAfterItsOperations(string day, decimal balance)
    {
        var balances = Of([Statement("2026-03-01", "2026-03-31", 1000m, 1160m)], Op("2026-03-10", -40m), Op("2026-03-20", 200m), Op("2026-04-02", -100m, null));

        Assert.Equal(balance, balances.At(1, Day(day)));
    }

    [Theory]
    [InlineData("2026-02-28", 1000)]
    [InlineData("2026-03-10", 960)]
    [InlineData("2026-03-31", 1160)]
    public void At_ClosingBalanceOnly_TakesTheOperationsOffIt(string day, decimal balance) =>
        Assert.Equal(balance, Of([Statement("2026-03-10", "2026-03-31", closing: 1160m)], Op("2026-03-10", -40m), Op("2026-03-20", 200m)).At(1, Day(day)));

    [Theory]
    [InlineData("2026-03-31", 530)]
    [InlineData("2026-04-10", 500)]
    [InlineData("2026-04-15", 500)]
    public void At_BalanceOfALaterDay_CountsWhatAnotherFileHasInBetween(string day, decimal balance) =>
        Assert.Equal(balance, Of([Statement("2026-03-01", "2026-03-31", closing: 500m, closingDay: "2026-04-15"), Statement("2026-04-01", "2026-04-30", id: 2)],
            Op("2026-03-10", -40m), Op("2026-04-10", -30m, 2)).At(1, Day(day)));

    [Fact]
    public void At_NoBalanceInAnyFile_CountsFromZeroAndSaysSo()
    {
        var balances = Of([Statement("2026-03-01", "2026-03-31")], Op("2026-03-10", -40m));

        Assert.Equal((0m, -40m, false), (balances.At(1, Day("2026-03-01")), balances.At(1, Day("2026-03-31")), balances.Known(1)));
    }

    [Theory]
    [InlineData("2026-03-31", -300)]
    [InlineData("2026-04-10", -20)]
    [InlineData("2026-04-30", -50)]
    public void At_MonthlyStatementsStartingAgainFromNothing_FollowsEachOne(string day, decimal balance) =>
        Assert.Equal(balance, Of([Statement("2026-03-01", "2026-03-31", 0m, -300m), Statement("2026-04-01", "2026-04-30", 0m, -50m, id: 2)],
            Op("2026-03-10", -300m), Op("2026-04-10", -20m, 2), Op("2026-04-20", -30m, 2)).At(1, Day(day)));

    [Fact]
    public void At_LineBookedAfterItsStatement_IsInItsClosingBalanceOnce() =>
        Assert.Equal(960m, Of([Statement("2026-03-01", "2026-03-31", 1000m, 960m)], Op("2026-03-31", -40m, booked: "2026-04-02")).At(1, Day("2026-04-30")));

    [Fact]
    public void At_PurchaseOfADeferredCard_MovesNothing()
    {
        var purchase = Op("2026-03-10", -40m);
        purchase.Deferred = true;

        Assert.Equal(1000m, Of([Statement("2026-03-01", "2026-03-31", 1000m, 1000m)], purchase).At(1, Day("2026-03-31")));
    }

    [Fact]
    public void Accounts_AccountWithoutAnyData_IsLeftOut() => Assert.Empty(Of([]).Accounts);
}

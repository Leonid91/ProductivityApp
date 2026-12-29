using System.Globalization;
using ProductivityApp.Finance.Model;
using ProductivityApp.Finance.Services;

namespace ProductivityApp.Finance.UnitTests.Services;

/// <summary>Which operations come back: a subscription does, paid by a deferred card or not; the monthly debit of that card does not.</summary>
public sealed class InsightsTests
{
    private static Transaction[] Monthly(string category, string brand, bool deferred = false, int[]? months = null) =>
        [.. (months ?? [1, 2, 3, 4, 5, 6]).Select(m => new Transaction
        {
            Id = m, AccountId = 1, Date = DateOnly.ParseExact(m.ToString("'2026-'00'-04'", CultureInfo.InvariantCulture), "yyyy-MM-dd", CultureInfo.InvariantCulture),
            Amount = -20m, Currency = "EUR", Brand = brand, RawLabel = brand, CategoryId = category, Deferred = deferred,
        })];

    [Fact]
    public void Detect_SameAmountEveryMonth_IsMonthly() =>
        Assert.Equal(6, RecurringDetector.Detect(Monthly("subscriptions", "Example Stream")).Count);

    [Fact]
    public void Detect_SubscriptionPaidByADeferredCard_IsMonthly() =>
        Assert.Equal(6, RecurringDetector.Detect(Monthly("subscriptions", "Example Stream", deferred: true)).Count);

    [Fact]
    public void Detect_SamePriceThreeMonthsInARowByADeferredCard_IsMonthly() =>
        Assert.Equal(3, RecurringDetector.Detect(Monthly("shopping", "Example Shop", deferred: true, months: [2, 3, 4])).Count);

    [Theory]
    [InlineData(2, 3)]
    [InlineData(2, 6)]
    public void Detect_SamePriceTwiceByADeferredCard_IsACoincidence(int first, int second) =>
        Assert.Empty(RecurringDetector.Detect(Monthly("shopping", "Example Shop", deferred: true, months: [first, second])));

    [Fact]
    public void Detect_SamePriceTwiceByAnotherCard_IsMonthlyAsBefore() =>
        Assert.Equal(2, RecurringDetector.Detect(Monthly("shopping", "Example Shop", months: [2, 3])).Count);

    [Fact]
    public void Detect_MonthlyDebitOfACard_IsNotRecurring() =>
        Assert.Empty(RecurringDetector.Detect(Monthly(Categories.CardSpending, "Deferred debit card")));
}

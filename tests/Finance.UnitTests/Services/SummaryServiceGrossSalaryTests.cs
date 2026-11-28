using ProductivityApp.Finance.Services;

namespace ProductivityApp.Finance.UnitTests.Services;

/// <summary>The gross salary entered in Settings, read back from its three settings.</summary>
public class SummaryServiceGrossSalaryTests
{
    [Theory]
    [InlineData("65000", "CAD", "year", 65000, SalaryPer.Year)]
    [InlineData("32.50", "EUR", "hour", 32.5, SalaryPer.Hour)]
    [InlineData("2500.5", "USD", "twoWeeks", 2500.5, SalaryPer.TwoWeeks)]
    [InlineData("5400", "CAD", "month", 5400, SalaryPer.Month)]
    [InlineData("250", "CAD", "day", 250, SalaryPer.Day)]
    public void Read_AmountCurrencyAndPer_GivesTheGrossSalary(string amount, string currency, string per, double expected, SalaryPer expectedPer)
    {
        var gross = GrossSalary.Read(amount, currency, per);

        Assert.Equal(new GrossSalary((decimal)expected, currency, expectedPer), gross);
    }

    [Theory]
    [InlineData("", "CAD", "year")]
    [InlineData("0", "CAD", "year")]
    [InlineData("-100", "CAD", "year")]
    [InlineData("65,000", "CAD", "year")]
    [InlineData("12.345", "CAD", "year")]
    [InlineData("65000", "", "year")]
    [InlineData("65000", "CAD", "week")]
    public void Read_NoAmountOrUnknownChoice_GivesNone(string amount, string currency, string per)
    {
        var gross = GrossSalary.Read(amount, currency, per);

        Assert.Null(gross);
    }

    [Theory]
    [InlineData("1", true)]
    [InlineData("1000000000000", true)]
    [InlineData("1000000000000.01", false)]
    [InlineData("0.01", true)]
    [InlineData("0.00", false)]
    [InlineData(".5", false)]
    [InlineData("1e5", false)]
    public void IsAmount_Text_SaysWhetherItIsAnAmountAboveZero(string text, bool expected)
    {
        var result = GrossSalary.IsAmount(text);

        Assert.Equal(expected, result);
    }
}

using ProductivityApp.Finance.Services;

namespace ProductivityApp.Finance.UnitTests.Services;

public class FormattingTests
{
    [Theory]
    [InlineData("2025-10-01", "2025-10-31", Granularity.Month, "October 2025")]
    [InlineData("2025-10-01", "2025-10-15", Granularity.Month, "October, from Wednesday 1 to Wednesday 15, 2025")]
    [InlineData("2025-01-01", "2025-12-31", Granularity.Year, "2025")]
    [InlineData("2025-03-01", "2025-12-31", Granularity.Year, "2025, from Saturday, March 1 to Wednesday, December 31")]
    [InlineData("2023-01-01", "2025-12-31", Granularity.Range, "From Sunday, January 1, 2023 to Wednesday, December 31, 2025")]
    public void PeriodTitle_WholeOrPartOfAPeriod_SaysWhatItCovers(string from, string to, Granularity granularity, string title)
    {
        var result = Formatting.PeriodTitle(DateOnly.Parse(from, System.Globalization.CultureInfo.InvariantCulture), DateOnly.Parse(to, System.Globalization.CultureInfo.InvariantCulture), granularity);

        Assert.Equal(title, result);
    }

    [Theory]
    [InlineData(1234.5, "CAD", false, "$1,234.50")]
    [InlineData(1234.5, "EUR", false, "€1,234.50")]
    [InlineData(1234.5, "CHF", false, "Fr. 1,234.50")]
    [InlineData(1234.5, "SEK", false, "kr 1,234.50")]
    [InlineData(1234.5, "PEN", false, "S/ 1,234.50")]
    [InlineData(1234.5, "JPY", false, "¥1,234.50")]
    [InlineData(1234.5, "BGN", false, "лв. 1,234.50")]
    [InlineData(1234.5, "BHD", false, "BHD 1,234.50")]
    [InlineData(1234.5, "AMD", false, "AMD 1,234.50")]
    [InlineData(1234.5, "XYZ", false, "XYZ 1,234.50")]
    [InlineData(-45.2, "GBP", false, "−£45.20")]
    [InlineData(2140.55, "USD", true, "+$2,140.55")]
    public void Money_AmountAndCurrency_WritesItAsTheInterfaceDoes(double value, string currency, bool sign, string written)
    {
        var result = Formatting.Money((decimal)value, currency, sign);

        Assert.Equal(written, result);
    }

    [Theory]
    [InlineData(1234567.5, "EUR", false, "1\u00A0234\u00A0567,50\u00A0€")]
    [InlineData(-45.2, "CAD", false, "−45,20\u00A0$")]
    [InlineData(2140.55, "CHF", true, "+2\u00A0140,55\u00A0Fr.")]
    public void Money_FrenchWayOfWritingAmounts_PutsACommaAndTheSymbolAfter(double value, string currency, bool sign, string written)
    {
        using var _ = Formatting.WriteAmounts("1 234,50");

        var result = Formatting.Money((decimal)value, currency, sign);

        Assert.Equal(written, result);
    }

    [Theory]
    [InlineData("1,234.50", "88.50%")]
    [InlineData("1 234,50", "88,50\u00A0%")]
    public void Percent_EachWayOfWritingAmounts_WritesTheShareThatWay(string format, string written)
    {
        using var _ = Formatting.WriteAmounts(format);

        var result = Formatting.Percent("88.50");

        Assert.Equal(written, result);
    }

    [Theory]
    [InlineData("1,234.50", "$1,000")]
    [InlineData("1 234,50", "1\u00A0000\u00A0$")]
    public void Money_Whole_HasNoDecimals(string format, string written)
    {
        using var _ = Formatting.WriteAmounts(format);

        var result = Formatting.Money(1000m, "CAD", whole: true);

        Assert.Equal(written, result);
    }

    [Fact]
    public void WriteAmounts_OnceDisposed_WritesAsBefore()
    {
        Formatting.WriteAmounts("1 234,50").Dispose();

        var result = Formatting.Money(1234.5m, "EUR");

        Assert.Equal("€1,234.50", result);
    }

    [Theory]
    [InlineData("DD/MM/YYYY", "03/10/2025")]
    [InlineData("DD month YYYY", "03 October 2025")]
    [InlineData("MM/DD/YYYY", "10/03/2025")]
    public void FormatDate_ChosenDateFormat_WritesTheDateThatWay(string format, string written)
    {
        var result = Formatting.FormatDate(new DateOnly(2025, 10, 3), format);

        Assert.Equal(written, result);
    }
}

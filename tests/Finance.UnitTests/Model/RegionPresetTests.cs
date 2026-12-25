using ProductivityApp.Finance.Model;
using ProductivityApp.Finance.Services;

namespace ProductivityApp.Finance.UnitTests.Model;

public class RegionPresetTests
{
    public static TheoryData<string> Regions => [.. RegionPreset.All.Select(r => r.Id)];

    [Theory]
    [MemberData(nameof(Regions))]
    public void All_EveryRegion_ProposesOnlyWhatTheAppOffers(string id)
    {
        var region = RegionPreset.Of(id);

        Assert.Contains(region.DateFormat, Formatting.DateFormats);
        Assert.Contains(region.AmountFormat, Formatting.AmountFormats);
        Assert.Contains(region.Id, SupportedBanks.Defaults().Select(c => c.Code));
    }

    [Theory]
    [InlineData("FR", "EUR", BankingSystem.France)]
    [InlineData("CA", "CAD", BankingSystem.NorthAmerica)]
    [InlineData("", "CAD", BankingSystem.NorthAmerica)]
    [InlineData(null, "CAD", BankingSystem.NorthAmerica)]
    public void Of_RegionCode_GivesItsCurrencyAndBankingSystem(string? id, string currency, BankingSystem system)
    {
        var region = RegionPreset.Of(id);

        Assert.Equal((currency, system), (region.Currency, region.System));
    }
}

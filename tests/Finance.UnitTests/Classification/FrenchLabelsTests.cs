using ProductivityApp.Finance.Classification;
using ProductivityApp.Finance.Model;

namespace ProductivityApp.Finance.UnitTests.Classification;

/// <summary>The shops and organisations that French statements name (FrenchLabels, FrenchBrands, FrenchShops).</summary>
public class FrenchLabelsTests
{
    private static Classifier France => new([], BankingSystem.France);

    [Theory]
    [InlineData("CB CARREFOUR DAC FACT 041125", "Carrefour Fuel")]
    [InlineData("CB DAC CARREFOUR FACT 041125", "Carrefour Fuel")]
    [InlineData("CARTE 08/03/25 CARREFOURDAC PL CB*0000", "Carrefour Fuel")]
    [InlineData("CARTE 13/03 MP*CARREFOUR DAC LYON", "Carrefour Fuel")]
    [InlineData("FACTURE CARTE DU 030925 CARREFOUR DAC LYON", "Carrefour Fuel")]
    [InlineData("CB E.LECLERC CARBU FACT 041125", "E.Leclerc Fuel")]
    [InlineData("CB ITM STATION FACT 041125", "Intermarché Fuel")]
    [InlineData("CB STATION U FACT 041125", "Super U Fuel")]
    [InlineData("CB AUCHAN CARBURAN FACT 041125", "Auchan Fuel")]        // cut by the terminal
    public void Classify_PumpOfASupermarket_IsFuelNotTheSupermarket(string label, string brand)
    {
        var result = France.Classify(label, -60m);

        Assert.Equal((brand, "car"), (result.Brand, result.CategoryId));
    }

    [Theory]
    [InlineData("CB CARREFOUR FACT 041125", "Carrefour", "groceries")]
    [InlineData("CB CARREFOUR CITY FACT 041125", "Carrefour", "groceries")]
    [InlineData("CB CARREFOUR BANQU FACT 041125", "Carrefour Banque", "bills")]
    [InlineData("CB TOTAL ACCESS FACT 041125", "TotalEnergies", "car")]
    [InlineData("CB PRINTEMPS LILLE FACT 041125", "Printemps", "shopping")]
    [InlineData("CB GALERIES LAFAYE FACT 041125", "Galeries Lafayette", "shopping")]
    [InlineData("CB GRANDE EPICERIE FACT 041125", "La Grande Épicerie", "groceries")]
    [InlineData("CB INDIGO PARIS FACT 041125", "Indigo", "car")]         // car parks, not the Canadian bookshop
    [InlineData("CB PHIE DU MARCHE FACT 041125", "Pharmacie", "health")]
    [InlineData("CARTE 06/12/24 HETM049 4 CB*0000", "H&M", "shopping")]
    [InlineData("CARTE 02/04/25 ESSOEVRYCOURCOU2 CB*0000", "Esso", "car")]
    [InlineData("CARTE17/10/25 LA VIE CLAIRE CB*0000", "La Vie Claire", "groceries")]
    [InlineData("PAIEMENT CB 0411 ST ETIENNE LIDL 4532 CARTE 1234", "Lidl", "groceries")]
    [InlineData("PAIEMENT CB 0411 LYON 03 MARIE BLACHERE CARTE 1234", "Marie Blachère", "restaurants")]
    [InlineData("ACHAT CB FNAC PARIS 12.11.25 CARTE NUMERO 123", "Fnac", "shopping")]
    [InlineData("CB OPTICAL CENTER FACT 041125", "Optical Center", "health")]          // the list of chains
    [InlineData("PRLV SEPA TOTALENERGIES ELECTRICITE ET GAZ", "TotalEnergies", "utilities")]
    [InlineData("PRLV SEPA BASIC-FIT 0000001", "Basic-Fit", "health")]
    [InlineData("PRLV DIAC LOCATION 000001", "Diac", "car")]
    public void Classify_FrenchBrand_IsNamedAndFiled(string label, string brand, string category)
    {
        var result = France.Classify(label, -20m);

        Assert.Equal((brand, category), (result.Brand, result.CategoryId));
    }

    [Theory]
    [InlineData("CB EXEMPLE VOLAILL FACT 041125", "groceries")]          // cut by the terminal
    [InlineData("CB CABINET DE RADI FACT 041125", "health")]
    [InlineData("CB DR EXEMPLE FACT 041125", "health")]
    [InlineData("CB SC-FOURNIL EXEM FACT 041125", "restaurants")]
    [InlineData("CB LE TORREFACTEUR FACT 041125", "groceries")]
    [InlineData("CB RESTAURANT LE PRINTEMPS FACT 041125", "restaurants")]
    [InlineData("CB TABAC DE LA POSTE FACT 041125", "shopping")]
    [InlineData("CB CAFE DE LA GARE FACT 041125", "restaurants")]
    [InlineData("CARTE 07/03 PEAGE AUTOROUTE EXEMPLE", "car")]
    [InlineData("CARTE 28/02 DAC EXEMPLE", "car")]
    public void Classify_ShopNoListHas_IsFiledByTheWordsOfItsName(string label, string category)
    {
        var result = France.Classify(label, -20m);

        Assert.Equal(category, result.CategoryId);
    }

    [Theory]
    [InlineData("CB LA BELLE MAISON FACT 041125")]                       // a whole word, not one cut from "MAISON DE SANTE"
    [InlineData("CB ESSONNE LOISIRS FACT 041125")]                       // the département, not Esso
    [InlineData("CB EXEMPLE DU QUARTIER ORANGE FACT 041125")]            // the town, not the phone company
    [InlineData("CARTE 08/12 EXO DU QUARTIER PARIS")]                    // not the trains of Montréal
    public void Classify_ShopThatOnlyLooksLikeABrand_IsLeftUnknown(string label)
    {
        var result = France.Classify(label, -20m);

        Assert.Equal((ValueSource.Default, "other"), (result.BrandSource, result.CategoryId));
    }

    [Theory]
    [InlineData("VIR SEPA CNAVTS ASSURANCE RETRAITE", "salary")]
    [InlineData("VIR SEPA EXEMPLE AGIRC ARRCO", "salary")]
    [InlineData("VIR SEPA ACME SAS PAYE NOVEMBRE", "salary")]
    [InlineData("VIR SEPA M EXEMPLE PENSION ALIMENTAIRE", "otherincome")]
    [InlineData("VIR SEPA FRANCE TRAVAIL", "otherincome")]
    [InlineData("VIR SEPA CPAM EXEMPLE INDEMNITES", "otherincome")]
    [InlineData("VIR SEPA CPAM EXEMPLE", "refunds")]
    [InlineData("VIR SEPA HARMONIE MUTUELLE SOINS", "refunds")]
    [InlineData("VIR SEPA BPCE VIE RACHAT", "transfers")]
    [InlineData("VIR SEPA MME ALEX SAMPLE", "transfers")]
    [InlineData("VIR SEPA MME ALEX SAMPLE VIR. VERS LIVRET A", "transfers")]
    public void Classify_MoneyReceived_IsASalaryOnlyWhenItIsPayOrAPension(string label, string category)
    {
        var result = France.Classify(label, 500m);

        Assert.Equal(category, result.CategoryId);
    }

    [Fact]
    public void Classify_CorrectionMadeForTheSupermarket_DoesNotApplyToItsPump()
    {
        var classifier = new Classifier([new BrandRule { MerchantKey = "CARREFOUR", Brand = "My shop", CategoryId = "groceries" }], BankingSystem.France);

        var result = classifier.Classify("CB CARREFOUR DAC FACT 041125", -60m);

        Assert.Equal(("Carrefour Fuel", "car"), (result.Brand, result.CategoryId));
    }

    [Fact]
    public void Classify_SameLabelInCanada_KeepsTheCanadianBrand()
    {
        var result = new Classifier([]).Classify("INDIGO 0000 MONTREAL", -20m);

        Assert.Equal(("Indigo", "shopping"), (result.Brand, result.CategoryId));
    }

    [Fact]
    public void All_EveryFrenchBrandAndChain_ReferencesAnExistingCategory()
    {
        var brands = FrenchBrands.All.Concat(FrenchShops.All);

        Assert.All(brands, b => Assert.True(Categories.Exists(b.CategoryId), b.Brand));
    }

    [Fact]
    public void ShopWords_EveryKindOfShop_IsAnExistingCategory()
    {
        var categories = FrenchBrands.ShopWords.Select(w => w.Category);

        Assert.All(categories, c => Assert.True(Categories.Exists(c), c));
    }
}

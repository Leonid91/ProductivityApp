using ProductivityApp.Finance.Text;

namespace ProductivityApp.Finance.Classification;

/// <summary>
/// Category names banks put in their exports and statements (French and English, Banque Nationale wording included),
/// mapped to the app's predefined categories.
/// </summary>
public static class BankCategories
{
    private static readonly (string Category, int Sign, string[] Names)[] Table =
    [
        ("cardpayments", 0, ["PAIEMENT CARTE DE CREDIT", "CREDIT CARD PAYMENT", "CREDIT CARD PAYMENTS"]),
        ("transfers", 0, ["TRANSFERT", "TRANSFERTS", "TRANSFER", "TRANSFERS", "VIREMENT ENTRE COMPTES", "VIREMENTS", "EXCHANGE", "TOPUP", "TOP UP"]),
        ("investments", 0, ["INVESTISSEMENTS", "INVESTISSEMENT", "INVESTMENTS", "INVESTMENT", "PLACEMENTS", "PLACEMENT", "EPARGNE", "SAVINGS", "REER", "CELI", "RRSP", "TFSA"]),
        ("salary", 1, ["SALAIRE", "PAIE", "PAYROLL", "SALARY", "PAYCHECK"]),
        ("otherincome", 1, ["REVENUS", "REVENU", "INCOME", "REVENU D'INTERETS", "REVENU D INTERETS", "INTEREST INCOME", "INTERETS", "INTEREST", "DIVIDENDES", "DIVIDENDS", "REMBOURSEMENT D'IMPOT", "TAX REFUND"]),
        ("refunds", 1, ["REMBOURSEMENT", "REMBOURSEMENTS", "REFUND", "REFUNDS"]),
        ("groceries", -1, ["EPICERIE", "EPICERIES", "GROCERIES", "GROCERY", "ALIMENTATION", "SUPERMARCHE", "DEPANNEUR"]),
        ("restaurants", -1, ["RESTAURANTS", "RESTAURANT", "RESTAURATION RAPIDE", "FAST FOOD", "CAFES", "CAFE", "NOURRITURE ET BOISSON", "NOURRITURE ET BOISSONS",
            "FOOD & DRINK", "FOOD AND DRINK", "DINING", "BARS", "BARS ET RESTAURANTS", "BAR ET ALCOOL", "BARS ET ALCOOL", "ALCOOL"]),
        ("transport", -1, ["TRANSPORT EN COMMUN", "PUBLIC TRANSIT", "TRANSIT", "LOCATION D'AUTO ET TAXI", "LOCATION D AUTO ET TAXI", "TAXI", "TAXIS", "RIDESHARE",
            "TRANSPORT", "TRANSPORTS", "TRAIN"]),
        ("car", -1, ["ESSENCE", "CARBURANT", "GAS", "FUEL", "GAS & FUEL", "AUTOMOBILE", "AUTO", "STATIONNEMENT", "PARKING", "ENTRETIEN AUTO", "AUTO & TRANSPORT", "CARBURANT ET ESSENCE", "GAS AND FUEL", "FUEL AND GAS"]),
        ("health", -1, ["PHARMACIE", "SANTE", "HEALTH", "MEDICAL", "SOINS DE SANTE", "DENTISTE", "PHARMACY", "HEALTH & FITNESS", "SPORT ET CONDITIONNEMENT",
            "DOCTEUR", "MEDECIN", "SALLE D'ENTRAINEMENT", "SALLE D ENTRAINEMENT", "DOCTOR", "DOCTORS", "PHYSICIAN", "GYM", "GYMS", "FITNESS"]),
        ("personal", -1, ["SALON DE COIFFURE", "COIFFURE", "SOINS PERSONNELS", "PERSONAL CARE", "BEAUTE", "BEAUTY", "ESTHETIQUE"]),
        ("telecom", -1, ["INTERNET", "TELEPHONE", "CELLULAIRE", "TELECOMMUNICATIONS", "TELECOM", "MOBILE", "PHONE", "TELEVISION ET INTERNET"]),
        ("utilities", -1, ["SERVICES PUBLICS", "UTILITIES", "ELECTRICITE", "HYDRO", "CHAUFFAGE", "EAU"]),
        ("housing", -1, ["LOGEMENT", "LOYER", "HYPOTHEQUE", "HYPOTHEQUE ET LOYER", "LOYER ET HYPOTHEQUE", "HOUSING", "RENT", "MORTGAGE", "RENT & MORTGAGE", "MAISON", "HOME"]),
        ("insurance", -1, ["ASSURANCE", "ASSURANCES", "INSURANCE", "ASSURANCE MALADIE", "HEALTH INSURANCE"]),
        ("entertainment", -1, ["DIVERTISSEMENT", "DIVERTISSEMENTS", "ENTERTAINMENT", "LOISIRS", "CINEMA", "SPECTACLES", "SORTIES", "JEUX"]),
        ("subscriptions", -1, ["ABONNEMENTS", "ABONNEMENT", "SUBSCRIPTIONS", "SUBSCRIPTION"]),
        ("shopping", -1, ["MAGASINAGE", "SHOPPING", "VETEMENTS", "VETEMENT", "CLOTHING", "ELECTRONIQUES ET LOGICIELS", "ELECTRONICS & SOFTWARE", "ELECTRONIQUE",
            "ARTICLES MENAGERS", "QUINCAILLERIE", "MARCHANDISES", "MERCHANDISE", "ACHATS"]),
        ("travel", -1, ["VOYAGE", "VOYAGES", "TRAVEL", "HEBERGEMENT", "HOTEL", "HOTELS", "AVIATION", "AVION", "COMPAGNIES AERIENNES", "AIRLINES", "AIR TRAVEL", "AIRFARE", "FLIGHTS"]),
        ("education", -1, ["EDUCATION", "ETUDES", "FRAIS DE SCOLARITE", "TUITION", "LIVRES"]),
        ("gifts", -1, ["DONS", "DONS ET CHARITE", "CHARITY", "GIFTS", "CADEAUX", "CADEAUX ET DONS", "GIFTS & DONATIONS", "GIFTS AND DONATIONS"]),
        ("fees", -1, ["FEE", "FRAIS", "FRAIS BANCAIRES", "BANK FEES", "FEES", "FEES & CHARGES", "PROTECTION ANTIFRAUDE", "INTERETS PAYES", "INTEREST CHARGES", "SERVICE CHARGES"]),
        ("insurance", -1, ["FINANCES ET ASSURANCES"]),
        ("taxes", -1, ["IMPOTS", "IMPOT", "TAXES", "TAX"]),
        ("cash", -1, ["RETRAIT", "RETRAITS", "RETRAIT D'ARGENT", "ATM", "CASH", "ATM WITHDRAWAL", "ESPECES"]),
    ];

    private static readonly Dictionary<string, (string Category, int Sign)> ByName = Build();

    private static Dictionary<string, (string, int)> Build()
    {
        var d = new Dictionary<string, (string, int)>(StringComparer.Ordinal);
        foreach (var (category, sign, names) in Table)
            foreach (var n in names) d.TryAdd(TextNorm.Fold(n), (category, sign));
        return d;
    }

    /// <summary>The app category for a bank's category name, or null when unknown or contradicted by the sign.</summary>
    public static string? Map(string bankCategory, decimal amount)
    {
        if (string.IsNullOrWhiteSpace(bankCategory)) return null;
        var f = TextNorm.Fold(bankCategory).Trim();
        if (!ByName.TryGetValue(f, out var hit)) return null;
        if (hit.Sign > 0 && amount < 0) return null;
        // Money coming back under a purchase heading is a refund; under "withdrawal" or "fees" it is not (a closed
        // placement filed under "Retrait" is the person's own money coming back, not a refund).
        if (hit.Sign < 0 && amount > 0) return hit.Category is "fees" or "cash" ? null : "refunds";
        return hit.Category;
    }
}

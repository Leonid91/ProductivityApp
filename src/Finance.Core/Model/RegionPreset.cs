namespace ProductivityApp.Finance.Model;

/// <summary>
/// What a region proposes in the installation steps (see Services.RegionSetup), each value changeable there and later in
/// Settings: its main currency and the central bank of its exchange rates, its banking system, how dates and amounts are
/// written, its week and its public holidays.
/// </summary>
/// <param name="Id">Its ISO 3166 code, the one of its banks in Settings > Information (<see cref="SupportedCountry"/>).</param>
/// <param name="RatesSource">The central bank, by the layout of its file (<see cref="CentralBank.Format"/>).</param>
/// <param name="CalendarFirstDay">0 Sunday, 1 Monday, 6 Saturday.</param>
/// <param name="WeekendDays">ISO numbers, Monday 1 to Sunday 7, comma separated.</param>
/// <param name="HoursPerWeek">The usual full-time week.</param>
/// <param name="Holidays">The calendars checked (<see cref="HolidayCalendar.Id"/>).</param>
/// <param name="Banks">The banks already ticked.</param>
public sealed record RegionPreset(string Id, string Name, string Currency, string RatesSource, BankingSystem System, string DateFormat, string AmountFormat,
    string CalendarFirstDay, string WeekendDays, string HoursPerWeek, IReadOnlyList<string> Holidays, IReadOnlyList<string> Banks)
{
    public static readonly RegionPreset Canada = new("CA", "Canada", "CAD", CentralBank.BankOfCanada.Format, BankingSystem.NorthAmerica, "YYYY-MM-DD", "1,234.50",
        "0", "6,7", "40", [HolidayCalendar.Canada.Id, HolidayCalendar.Quebec.Id], [KnownBanks.National]);

    public static readonly RegionPreset France = new("FR", "France", "EUR", CentralBank.Ecb.Format, BankingSystem.France, "DD/MM/YYYY", "1 234,50",
        "1", "6,7", "35", [HolidayCalendar.France.Id], []);

    /// <summary>The regions to choose from.</summary>
    public static readonly IReadOnlyList<RegionPreset> All = [Canada, France];

    /// <summary>The region of this code; Canada when none was chosen (a database from before the regions).</summary>
    public static RegionPreset Of(string? id) => All.FirstOrDefault(r => r.Id == id) ?? Canada;
}

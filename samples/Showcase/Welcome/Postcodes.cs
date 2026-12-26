namespace Showcase.Welcome;

/// <summary>Some Danish postcodes; a real site asks a register.</summary>
public static class Postcodes
{
    private static readonly Dictionary<string, string> Cities = new()
    {
        ["1050"] = "København K", ["1620"] = "København V", ["2000"] = "Frederiksberg", ["2100"] = "København Ø", ["2200"] = "København N", ["2300"] = "København S",
        ["2500"] = "Valby", ["2800"] = "Kongens Lyngby", ["2900"] = "Hellerup", ["3000"] = "Helsingør", ["3400"] = "Hillerød", ["3700"] = "Rønne", ["4000"] = "Roskilde",
        ["4100"] = "Ringsted", ["4200"] = "Slagelse", ["4300"] = "Holbæk", ["4600"] = "Køge", ["4700"] = "Næstved", ["4800"] = "Nykøbing F", ["5000"] = "Odense C",
        ["5700"] = "Svendborg", ["6000"] = "Kolding", ["6100"] = "Haderslev", ["6200"] = "Aabenraa", ["6400"] = "Sønderborg", ["6700"] = "Esbjerg", ["6760"] = "Ribe",
        ["7000"] = "Fredericia", ["7100"] = "Vejle", ["7400"] = "Herning", ["7500"] = "Holstebro", ["7700"] = "Thisted", ["7800"] = "Skive", ["8000"] = "Aarhus C",
        ["8200"] = "Aarhus N", ["8600"] = "Silkeborg", ["8700"] = "Horsens", ["8800"] = "Viborg", ["8900"] = "Randers C", ["9000"] = "Aalborg", ["9800"] = "Hjørring", ["9900"] = "Frederikshavn", ["9990"] = "Skagen"
    };

    /// <summary>The city, or null.</summary>
    public static string? Find(string? postcode) => postcode is null ? null : Cities.GetValueOrDefault(postcode.Trim());
}

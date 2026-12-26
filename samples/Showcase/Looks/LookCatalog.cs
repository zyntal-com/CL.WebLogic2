namespace Showcase.Looks;

/// <summary>The looks a visitor can choose.</summary>
public static class LookCatalog
{
    /// <summary>The theme of a first visit.</summary>
    public const string DefaultTheme = "plainsong";

    /// <summary>Follows the visitor's system.</summary>
    public const string DefaultScheme = "auto";

    /// <summary>All 16 themes of WebLogic.UIKit.</summary>
    public static IReadOnlyList<LookTheme> Themes { get; } =
    [
        new("plainsong", "Calm and clear, with a teal accent. The one to start with when nothing special is asked for.", "any site"),
        new("ledger", "Small, square and tight, with the whole table drawn up. Made for people who work in it all day.", "finance, stock, admin"),
        new("linocut", "Carved like a print: thick outlines, hard shadows, and buttons that drop onto their shadow.", "shops, events, campaigns"),
        new("marginalia", "Set like a good book. Serif text, underlined fields and boxes with a fine double frame.", "articles, archives, law"),
        new("pebble", "Smooth and friendly, with round shapes everywhere and plenty of room.", "consumer apps, schools"),
        new("kiln", "Shaped by hand in clay. No two corners are the same, and buttons sink when pressed.", "craft, food, hospitality"),
        new("switchyard", "A control room: capitals, sunken fields and signal colours that stand out when something is wrong.", "operations, monitoring"),
        new("broadside", "A printed poster. Huge headings, heavy rules, no curves at all.", "magazines, culture"),
        new("glasshouse", "Light through panes, with large round corners over a soft coloured backdrop.", "travel, wellness, portals"),
        new("telex", "One typewriter face in one size. Dashes, capitals and spacing do all the work.", "developer tools, logs"),
        new("planroom", "An architect's drawing with hairlines on a faint grid.", "building, engineering"),
        new("velvet", "Quiet luxury: tall fields, wide margins, light serif headings and hardly a line.", "hotels, fashion, galleries"),
        new("waymark", "The easiest one to read. Large text, strong borders and a big marker around what is in focus.", "public services, health"),
        new("enamel", "Glossy buttons with a bright edge and a springy press.", "media, tools, games"),
        new("foldwork", "Folded from coloured paper: flat planes, and a turned corner on every card.", "associations, education"),
        new("uplink", "Strict and compact, for screens full of live numbers: hairlines, cool greys and one electric blue.", "networks, servers, dashboards")
    ];

    /// <summary>Light, dark, or as the system.</summary>
    public static IReadOnlyList<string> Schemes { get; } = ["light", "dark", DefaultScheme];

    /// <summary>The size of a visitor who has not chosen.</summary>
    public const string DefaultSize = "m";

    /// <summary>The kit's five sizes.</summary>
    public static IReadOnlyList<(string Name, string Title)> Sizes { get; } = [("xs", "Extra small"), ("s", "Small"), (DefaultSize, "Normal"), ("l", "Large"), ("xl", "Extra large")];

    /// <summary>The theme with this name, or null.</summary>
    public static LookTheme? Find(string? name) => Themes.FirstOrDefault(theme => theme.Name == name);
}

using CL.WebLogic.Forms.Models;

namespace CL.WebLogic.UiKits.Models;

/// <summary>
/// A UI kit: how a site's CSS framework (or its own styles) wants forms, toasts, dialogs and widgets marked up. Built
/// from a kit file with everything it <c>extends</c> already merged in; immutable.
/// </summary>
public sealed class WebUiKit
{
    private readonly WebUiKitElement?[][] _parts;
    private readonly WebUiKitFieldLayout[] _layouts;

    internal WebUiKit(string name, IReadOnlyList<string> chain, string source, WebUiKitElement?[][] parts, WebUiKitFieldLayout[] layouts)
    {
        Name = name;
        Chain = chain;
        Source = source;
        _parts = parts;
        _layouts = layouts;
    }

    /// <summary>Kit name.</summary>
    public string Name { get; }

    /// <summary>This kit and the kits it extends, nearest first.</summary>
    public IReadOnlyList<string> Chain { get; }

    /// <summary>Where the kit came from (a file name, a resource name), for messages.</summary>
    public string Source { get; }

    /// <summary>Class of an invalid input.</summary>
    public string InvalidClass { get; internal init; } = "";

    /// <summary>Class added to the field element of an invalid input.</summary>
    public string InvalidFieldClass { get; internal init; } = "";

    /// <summary>The buttons come submit first.</summary>
    public bool SubmitFirst { get; internal init; }

    /// <summary>Class of a widget.</summary>
    public string WidgetClass { get; internal init; } = "";

    /// <summary>Class of a widget area.</summary>
    public string WidgetAreaClass { get; internal init; } = "";

    /// <summary>Class of a dashboard.</summary>
    public string DashboardClass { get; internal init; } = "";

    /// <summary>Class of a dashboard zone.</summary>
    public string DashboardZoneClass { get; internal init; } = "";

    /// <summary>Stylesheets (asset paths), in order.</summary>
    public IReadOnlyList<string> Styles { get; internal init; } = [];

    /// <summary>Scripts, in order.</summary>
    public IReadOnlyList<WebUiKitScript> Scripts { get; internal init; } = [];

    /// <summary>What the browser needs of the kit (plain JSON values).</summary>
    internal IReadOnlyDictionary<string, object?> Client { get; init; } = new Dictionary<string, object?>();

    /// <summary>The part of <see cref="Client"/> a form needs when it uses another kit than the site.</summary>
    internal IReadOnlyDictionary<string, object?> ClientForm { get; init; } = new Dictionary<string, object?>();

    /// <summary>An element of a form for a field of <paramref name="type"/> (null: not about a field), or null when the kit leaves it out.</summary>
    public WebUiKitElement? Part(WebUiKitPart part, WebFieldType? type = null) => _parts[Index(type)][(int)part];

    /// <summary>The order of a field's elements.</summary>
    public WebUiKitFieldLayout Layout(WebFieldType? type = null) => _layouts[Index(type)];

    private static int Index(WebFieldType? type) => type is { } t ? (int)t + 1 : 0;
}

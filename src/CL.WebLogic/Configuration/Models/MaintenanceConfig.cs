using CodeLogic.Core.Configuration;

namespace CL.WebLogic.Configuration.Models;

/// <summary>
/// Maintenance mode: the site answers 503 with the error page and <c>Retry-After</c>. Off by default. Applied live
/// (no restart); code turns it on and off with <c>WebMaintenanceMode</c>.
/// </summary>
public sealed class MaintenanceConfig
{
    /// <summary>Maintenance mode is on. While set here, code cannot turn it off.</summary>
    [ConfigField(Label = "Enabled", Description = "Answer 503 to everyone but health probes, the sign-in pages and the admins named below.",
        Group = "Maintenance", Order = 1)]
    public bool Enabled { get; set; }

    /// <summary>The <c>Retry-After</c> of the 503 answers, unless code gave another when turning it on.</summary>
    [ConfigField(Label = "Retry After (s)", Min = 1, Max = 86400, Group = "Maintenance", Order = 2)]
    public int RetryAfterSeconds { get; set; } = 300;

    /// <summary>Signed-in members of any of these groups use the site as usual.</summary>
    [ConfigField(Label = "Allow Groups", Description = "Groups that get through, e.g. admins.", Group = "Maintenance", Order = 3)]
    public List<string> AllowGroups { get; set; } = [];

    /// <summary>Signed-in users with any of these permissions use the site as usual.</summary>
    [ConfigField(Label = "Allow Permissions", Description = "Permissions that get through, e.g. site.maintenance.", Group = "Maintenance", Order = 4)]
    public List<string> AllowPermissions { get; set; } = [];

    /// <summary>
    /// Paths (and everything below them) open to everyone, besides <c>Security.LoginPath</c>, the probe paths and
    /// theme and client files and the CSRF token endpoint. Name the other steps of signing in here, such as the two-factor page.
    /// </summary>
    [ConfigField(Label = "Allow Paths", Description = "Path prefixes open during maintenance, e.g. /account/two-factor.", Group = "Maintenance", Order = 5, Collapsed = true)]
    public List<string> AllowPaths { get; set; } = [];

    /// <summary>The problems with these settings.</summary>
    public IEnumerable<string> Validate()
    {
        if (RetryAfterSeconds is < 1 or > 86400)
            yield return "Maintenance.RetryAfterSeconds must be between 1 and 86400";
        foreach (var path in AllowPaths.Where(p => p.Length < 2 || p[0] != '/' || p[1] == '/'))
            yield return $"Maintenance.AllowPaths: '{path}' must be a local path below '/'";
    }
}

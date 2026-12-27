using System.Text.Json.Serialization;
using CodeLogic.Core.Configuration;

namespace CL.WebLogic.Configuration.Models;

/// <summary>Forms: rendering, anti-bot checks, uploads and lookups.</summary>
public sealed class FormsConfig
{
    /// <summary>Add a hidden honeypot field; submissions that fill it are rejected.</summary>
    [ConfigField(Label = "Honeypot", Group = "Forms", Order = 2)]
    public bool Honeypot { get; set; } = true;

    /// <summary>Reject submissions faster than this after the form was rendered (0 = off).</summary>
    [ConfigField(Label = "Min Submit (s)", Min = 0, Max = 60, Group = "Forms", Order = 3)]
    public int MinSubmitSeconds { get; set; } = 2;

    /// <summary>Reject submissions of forms rendered longer ago than this.</summary>
    [ConfigField(Label = "Max Form Age (min)", Min = 5, Max = 10080, Group = "Forms", Order = 4, Collapsed = true)]
    public int MaxFormAgeMinutes { get; set; } = 480;

    /// <summary>Default maximum upload size per file.</summary>
    [ConfigField(Label = "Max File Size (bytes)", Min = 1024, Max = 2147483647, Group = "Forms", Order = 5)]
    public long MaxFileBytes { get; set; } = 10 * 1024 * 1024;

    /// <summary>Default allowed upload extensions.</summary>
    [ConfigField(Label = "Allowed Extensions", Group = "Forms", Order = 6, Collapsed = true)]
    public List<string> AllowedExtensions { get; set; } = [".jpg", ".jpeg", ".png", ".gif", ".webp", ".pdf", ".txt", ".csv", ".docx", ".xlsx"];

    /// <summary>CL.Storage connection uploads are saved to by the default upload sink.</summary>
    [ConfigField(Label = "Upload Storage Connection", Group = "Forms", Order = 7, Collapsed = true)]
    public string UploadStorageConnection { get; set; } = "Default";

    /// <summary>Folder (in the storage connection) uploads are saved under.</summary>
    [ConfigField(Label = "Upload Folder", Group = "Forms", Order = 8, Collapsed = true)]
    public string UploadFolder { get; set; } = "uploads";

    /// <summary>Rate-limit policy for remote field validation and option lookups.</summary>
    [ConfigField(Label = "Endpoint Rate Policy", Group = "Forms", Order = 9, Collapsed = true)]
    public string EndpointRatePolicy { get; set; } = "forms";

    /// <summary>Hosts HTTP lookup providers may call (exact host names).</summary>
    [ConfigField(Label = "Lookup Hosts", Description = "Hosts that HTTP option lookups may call.", Group = "Forms", Order = 10, Collapsed = true)]
    public List<string> AllowedLookupHosts { get; set; } = [];

    /// <summary>Size of one part when a file field takes uploads in parts (<c>[WebFile(InParts = true)]</c>).</summary>
    [ConfigField(Label = "Upload Part Size (bytes)", Min = 65536, Max = 67108864, Group = "Forms", Order = 11, Collapsed = true, RequiresRestart = true)]
    public int UploadPartBytes { get; set; } = 2 * 1024 * 1024;

    /// <summary>Folder unfinished uploads wait in (empty = the system's temporary folder). With more than one server it must be shared.</summary>
    [ConfigField(Label = "Part Upload Folder", Description = "Empty: the system's temporary folder. Share it between servers.", Group = "Forms", Order = 12, Collapsed = true)]
    public string PartUploadFolder { get; set; } = "";

    /// <summary>How long an upload in parts may wait for its form.</summary>
    [ConfigField(Label = "Part Upload Lifetime (min)", Min = 5, Max = 10080, Group = "Forms", Order = 13, Collapsed = true)]
    public int PartUploadLifetimeMinutes { get; set; } = 720;

    /// <summary>The most bytes the waiting uploads of everybody may hold on disk together; more is refused until some are finished or expired.</summary>
    [ConfigField(Label = "Part Uploads Waiting (bytes)", Min = 1048576, Group = "Forms", Order = 14, Collapsed = true)]
    public long PartUploadMaxWaitingBytes { get; set; } = 5L * 1024 * 1024 * 1024;

    /// <summary>
    /// The most bytes the waiting uploads of one visitor (user, or client address) may take together. The first file always
    /// fits, so a file field may allow larger files than this.
    /// </summary>
    [ConfigField(Label = "Part Uploads Waiting per Visitor (bytes)", Description = "One user, or one client address when nobody is signed in.", Min = 1048576, Group = "Forms", Order = 15, Collapsed = true)]
    public long PartUploadMaxWaitingBytesPerVisitor { get; set; } = 1024 * 1024 * 1024;

    /// <summary>
    /// An upload that is not complete is forgotten when no part came for this long. One for which nothing has come at all is
    /// forgotten after 5 minutes (or this, when shorter).
    /// </summary>
    [ConfigField(Label = "Part Upload Idle (min)", Min = 1, Max = 10080, Group = "Forms", Order = 16, Collapsed = true)]
    public int PartUploadIdleMinutes { get; set; } = 30;

    /// <summary>The most uploads of one visitor (user, or client address) that may wait at the same time, finished or not.</summary>
    [ConfigField(Label = "Part Uploads Waiting per Visitor (files)", Description = "One user, or one client address when nobody is signed in.", Min = 1, Max = 10000, Group = "Forms", Order = 17, Collapsed = true)]
    public int PartUploadMaxWaitingPerVisitor { get; set; } = 50;

    /// <summary>Removed in 5.2: startup fails while it is set. Use <see cref="WebLogicConfig.UiKit"/>.</summary>
    [Obsolete("Removed in 5.2: use WebLogicConfig.UiKit.")]
    [ConfigField(Label = "Renderer (removed)", Description = "Removed in 5.2: use UI Kit.", Group = "Forms", Order = 99, Collapsed = true)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Renderer { get; set; }

    /// <summary>The range errors of the settings for uploads in parts (called by <see cref="WebLogicConfig.Validate"/>).</summary>
    internal IEnumerable<string> Validate()
    {
        (string Name, long Value, long Min, long Max)[] ranges =
        [
            (nameof(UploadPartBytes), UploadPartBytes, 65536, 67108864),
            (nameof(PartUploadLifetimeMinutes), PartUploadLifetimeMinutes, 5, 10080),
            (nameof(PartUploadIdleMinutes), PartUploadIdleMinutes, 1, 10080),
            (nameof(PartUploadMaxWaitingBytes), PartUploadMaxWaitingBytes, 1048576, long.MaxValue),
            (nameof(PartUploadMaxWaitingBytesPerVisitor), PartUploadMaxWaitingBytesPerVisitor, 1048576, long.MaxValue),
            (nameof(PartUploadMaxWaitingPerVisitor), PartUploadMaxWaitingPerVisitor, 1, 10000),
        ];
        return ranges.Where(r => r.Value < r.Min || r.Value > r.Max)
            .Select(r => r.Max == long.MaxValue ? $"Forms.{r.Name} must be at least {r.Min}" : $"Forms.{r.Name} must be between {r.Min} and {r.Max}");
    }
}

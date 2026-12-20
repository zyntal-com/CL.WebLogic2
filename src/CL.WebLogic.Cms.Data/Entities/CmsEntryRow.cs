using CL.Data;
using CL.WebLogic.Data.Entities;

namespace CL.WebLogic.Cms.Data.Entities;

/// <summary>A CMS entry: the columns it is found, listed and checked by, plus the entry as JSON.</summary>
[Table(Name = "wl_cms_entries")]
[MySqlTable(Collation = WebDataCollations.MySql)]
[CompositeIndex("ux_wl_cms_entries_slug", nameof(TenantId), nameof(Type), nameof(Slug), Unique = true)]
[CompositeIndex("ix_wl_cms_entries_list", nameof(TenantId), nameof(Type), nameof(Status), nameof(SortUtc))]
public sealed class CmsEntryRow
{
    /// <summary>Entry id.</summary>
    [Column(Name = "id", DataType = DataType.String, Size = 64, Primary = true, NotNull = true)]
    [SqlServerColumn(Collation = WebDataCollations.SqlServer)]
    public string Id { get; set; } = string.Empty;

    /// <summary>Tenant ("" without tenants).</summary>
    [Column(Name = "tenant_id", DataType = DataType.String, Size = 128, NotNull = true)]
    [SqlServerColumn(Collation = WebDataCollations.SqlServer)]
    public string TenantId { get; set; } = string.Empty;

    /// <summary>Content type.</summary>
    [Column(Name = "type", DataType = DataType.String, Size = 64, NotNull = true)]
    [SqlServerColumn(Collation = WebDataCollations.SqlServer)]
    public string Type { get; set; } = string.Empty;

    /// <summary>Slug (unique per tenant and type).</summary>
    [Column(Name = "slug", DataType = DataType.String, Size = 200, NotNull = true)]
    [SqlServerColumn(Collation = WebDataCollations.SqlServer)]
    public string Slug { get; set; } = string.Empty;

    /// <summary>Status (0 draft, 1 published, 2 unpublished).</summary>
    [Column(Name = "status", DataType = DataType.TinyInt, NotNull = true)]
    public int Status { get; set; }

    /// <summary>The entry's version: each update names the one it replaces.</summary>
    [Column(Name = "version", DataType = DataType.BigInt, NotNull = true)]
    public long Version { get; set; }

    /// <summary>Listing order: publish time when published, otherwise the last update (UTC).</summary>
    [Column(Name = "sort_utc", DataType = DataType.DateTime, NotNull = true)]
    public DateTime SortUtc { get; set; }

    /// <summary>The whole entry (including the published content) as JSON.</summary>
    [Column(Name = "entry_json", DataType = DataType.Text, NotNull = true)]
    public string EntryJson { get; set; } = "{}";
}

using CL.Data;
using CL.WebLogic.Data.Entities;

namespace CL.WebLogic.Cms.Data.Entities;

/// <summary>An old slug and the live slug it redirects to.</summary>
[Table(Name = "wl_cms_redirects")]
[MySqlTable(Collation = WebDataCollations.MySql)]
[CompositeIndex("ix_wl_cms_redirects_to", nameof(TenantId), nameof(Type), nameof(ToSlug))]
public sealed class CmsRedirectRow
{
    /// <summary>SHA-256 (hex) of tenant, type and old slug.</summary>
    [Column(Name = "redirect_key", DataType = DataType.FixedString, Size = 64, Primary = true, NotNull = true)]
    [SqlServerColumn(Collation = WebDataCollations.SqlServer)]
    public string RedirectKey { get; set; } = string.Empty;

    /// <summary>Tenant.</summary>
    [Column(Name = "tenant_id", DataType = DataType.String, Size = 128, NotNull = true)]
    [SqlServerColumn(Collation = WebDataCollations.SqlServer)]
    public string TenantId { get; set; } = string.Empty;

    /// <summary>Content type.</summary>
    [Column(Name = "type", DataType = DataType.String, Size = 64, NotNull = true)]
    [SqlServerColumn(Collation = WebDataCollations.SqlServer)]
    public string Type { get; set; } = string.Empty;

    /// <summary>The old slug.</summary>
    [Column(Name = "from_slug", DataType = DataType.String, Size = 200, NotNull = true)]
    [SqlServerColumn(Collation = WebDataCollations.SqlServer)]
    public string FromSlug { get; set; } = string.Empty;

    /// <summary>The live slug.</summary>
    [Column(Name = "to_slug", DataType = DataType.String, Size = 200, NotNull = true)]
    [SqlServerColumn(Collation = WebDataCollations.SqlServer)]
    public string ToSlug { get; set; } = string.Empty;
}

using CL.Data;

namespace CL.WebLogic.Data.Entities;

/// <summary>A user: lookup columns, the lockout counters (updated atomically) and the full record as JSON.</summary>
[Table(Name = "wl_users")]
[MySqlTable(Collation = WebDataCollations.MySql)]
[CompositeIndex("ux_wl_users_scope_name", nameof(TenantScope), nameof(NormalizedUserName), Unique = true)]
[CompositeIndex("ux_wl_users_scope_email", nameof(TenantScope), nameof(NormalizedEmail), Unique = true)]
public sealed class UserRow
{
    /// <summary>User id.</summary>
    [Column(Name = "id", DataType = DataType.String, Size = 64, Primary = true, NotNull = true)]
    [SqlServerColumn(Collation = WebDataCollations.SqlServer)]
    public string Id { get; set; } = string.Empty;

    /// <summary>Upper-case user name (unique within the tenant scope).</summary>
    [Column(Name = "normalized_user_name", DataType = DataType.String, Size = 256, NotNull = true, Index = true)]
    [SqlServerColumn(Collation = WebDataCollations.SqlServer)]
    public string NormalizedUserName { get; set; } = string.Empty;

    /// <summary>Upper-case e-mail address (unique within the tenant scope when set).</summary>
    [Column(Name = "normalized_email", DataType = DataType.String, Size = 320, Index = true)]
    [SqlServerColumn(Collation = WebDataCollations.SqlServer)]
    public string? NormalizedEmail { get; set; }

    /// <summary>Tenant.</summary>
    [Column(Name = "tenant_id", DataType = DataType.String, Size = 128, Index = true)]
    [SqlServerColumn(Collation = WebDataCollations.SqlServer)]
    public string? TenantId { get; set; }

    /// <summary>The tenant id, or the empty string for users without a tenant (so the unique indexes treat them as one scope).</summary>
    [Column(Name = "tenant_scope", DataType = DataType.String, Size = 128, NotNull = true)]
    [SqlServerColumn(Collation = WebDataCollations.SqlServer)]
    public string TenantScope { get; set; } = string.Empty;

    /// <summary>Failed sign-ins since the last success (authoritative over the JSON).</summary>
    [Column(Name = "failed_access_count", DataType = DataType.Int, NotNull = true)]
    public int FailedAccessCount { get; set; }

    /// <summary>Locked until (UTC; authoritative over the JSON).</summary>
    [Column(Name = "lockout_end_utc", DataType = DataType.DateTime)]
    public DateTime? LockoutEndUtc { get; set; }

    /// <summary>Created (UTC).</summary>
    [Column(Name = "created_utc", DataType = DataType.DateTime, NotNull = true, Index = true)]
    public DateTime CreatedUtc { get; set; }

    /// <summary>The WebUser as JSON.</summary>
    [Column(Name = "record_json", DataType = DataType.Text, NotNull = true)]
    public string RecordJson { get; set; } = "{}";
}

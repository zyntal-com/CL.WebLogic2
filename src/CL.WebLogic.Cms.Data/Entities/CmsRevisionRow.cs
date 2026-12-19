using CL.Data;
using CL.WebLogic.Data.Entities;

namespace CL.WebLogic.Cms.Data.Entities;

/// <summary>One revision of an entry's content.</summary>
[Table(Name = "wl_cms_revisions")]
[MySqlTable(Collation = WebDataCollations.MySql)]
public sealed class CmsRevisionRow
{
    /// <summary>"{entry id}:{number}".</summary>
    [Column(Name = "revision_key", DataType = DataType.String, Size = 80, Primary = true, NotNull = true)]
    [SqlServerColumn(Collation = WebDataCollations.SqlServer)]
    public string RevisionKey { get; set; } = string.Empty;

    /// <summary>Entry id.</summary>
    [Column(Name = "entry_id", DataType = DataType.String, Size = 64, NotNull = true, Index = true)]
    [SqlServerColumn(Collation = WebDataCollations.SqlServer)]
    public string EntryId { get; set; } = string.Empty;

    /// <summary>Revision number.</summary>
    [Column(Name = "number", DataType = DataType.Int, NotNull = true)]
    public int Number { get; set; }

    /// <summary>The revision as JSON.</summary>
    [Column(Name = "revision_json", DataType = DataType.Text, NotNull = true)]
    public string RevisionJson { get; set; } = "{}";
}

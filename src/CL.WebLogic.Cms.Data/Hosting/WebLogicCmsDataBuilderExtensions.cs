using CL.Data.Mapping;
using CL.WebLogic.Cms.Data.Entities;
using CL.WebLogic.Cms.Data.Stores;
using CL.WebLogic.Cms.Stores;
using CL.WebLogic.Data.Hosting;
using CL.WebLogic.Data.Models;
using CL.WebLogic.Data.Services;
using CL.WebLogic.Hosting.Services;
using CodeLogic.Core.Results;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CL.WebLogic.Cms.Data.Hosting;

/// <summary>Registers the CMS database store.</summary>
public static class WebLogicCmsDataBuilderExtensions
{
    /// <summary>The CMS tables, for migration scripts (<c>db.Schema.ScriptAsync(maps)</c>).</summary>
    public static IReadOnlyList<Result<EntityMap>> Tables() =>
        [WebDataTables.Map<CmsEntryRow>(), WebDataTables.Map<CmsRevisionRow>(), WebDataTables.Map<CmsRedirectRow>()];

    /// <summary>
    /// Keeps CMS content in the CL.Data connection <paramref name="connectionName"/> (<c>wl_cms_*</c> tables, created
    /// at startup). Load <c>DataLibrary</c> and a provider library before WebLogic.
    /// </summary>
    public static WebLogicBuilder UseCmsDataStore(this WebLogicBuilder builder, string connectionName = "Default")
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionName);
        builder.Services.Replace(ServiceDescriptor.Singleton<IWebCmsStore>(sp =>
            new DataCmsStore(new WebDataDatabase(sp.GetRequiredService<IWebLibraryResolver>(), new WebDataOptions { ConnectionName = connectionName }))));
        return builder.AddDataTables(new WebDataTables(connectionName, Tables));
    }
}

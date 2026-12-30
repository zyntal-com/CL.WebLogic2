using CL.WebLogic.Auth.ApiKeys;
using CL.WebLogic.Booking.Services;
using CL.WebLogic.Auth.Notifications;
using CL.WebLogic.Auth.Throttling;
using CL.WebLogic.Auth.Tokens;
using CL.WebLogic.Auth.Passkeys;
using CL.WebLogic.Auth.TwoFactor;
using CL.WebLogic.Auth.Users;
using CL.WebLogic.Caching.Services;
using CL.WebLogic.Configuration.Services;
using CL.WebLogic.Dashboard.Services;
using CL.WebLogic.Forms.Models;
using CL.WebLogic.Forms.Services;
using CL.WebLogic.Forms.Uploads.Parts;
using CL.WebLogic.Hosting.Models;
using CL.WebLogic.Realtime.Services;
using CL.WebLogic.Security.RateLimiting;
using CL.WebLogic.Security.Services;
using CL.WebLogic.Security.Sessions;
using CL.WebLogic.Widgets.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace CL.WebLogic.Hosting.Services;

/// <summary>
/// Inspects the registered contracts for state that only lives in this process. Used by
/// <see cref="ClusterGuard"/> at startup; apps can call it from their own diagnostics.
/// </summary>
public sealed class ClusterReadinessCheck
{
    /// <summary>Contracts whose state must be shared: per-node copies break sign-in, replay protection or limits.</summary>
    public static IReadOnlyList<(Type Contract, string Why)> SharedContracts { get; } =
    [
        (typeof(IWebSessionStore), "a session created on one node is unknown on the others"),
        (typeof(IWebUserStore), "accounts would differ per node"),
        (typeof(IWebApiKeyStore), "API keys would differ per node"),
        (typeof(IWebRecoveryCodeStore), "a used recovery code would still work on other nodes"),
        (typeof(IWebPasskeyStore), "passkeys registered on one node would be unknown on the others"),
        (typeof(IWebOneTimeUseStore), "TOTP codes and single-use links could be replayed on another node"),
        (typeof(IWebLoginThrottle), "each node would allow the full number of login attempts"),
        (typeof(IWebRateLimitStore), "each node would apply its own limits (N nodes = N× the limit)"),
        (typeof(IWebRealtimeBackplane), "realtime messages would only reach clients on the publishing node"),
        (typeof(IWebSecurityNotifier), "security mail would be written to a local outbox"),
        (typeof(IWebBookingStore), "the same time could be held or booked once on every node")
    ];

    /// <summary>Contracts where per-node state is inconsistent but not unsafe.</summary>
    public static IReadOnlyList<(Type Contract, string Why)> AdvisedContracts { get; } =
    [
        (typeof(IWebWidgetSettingsStore), "widget settings would differ per node"),
        (typeof(IWebDashboardLayoutStore), "dashboards would differ per node"),
        (typeof(IWebFragmentCache), "evicting a tag only clears this node's fragments"),
        (typeof(Maintenance.Services.IWebMaintenanceStore), "maintenance mode turned on in code would only apply on one node")
    ];

    private readonly IServiceProvider _services;
    private readonly WebLogicConfigHolder _config;
    private readonly IHostEnvironment _environment;

    /// <summary>Creates the check.</summary>
    public ClusterReadinessCheck(IServiceProvider services, WebLogicConfigHolder config, IHostEnvironment environment)
    {
        _services = services ?? throw new ArgumentNullException(nameof(services));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _environment = environment ?? throw new ArgumentNullException(nameof(environment));
    }

    /// <summary>Evaluates the current registrations.</summary>
    public ClusterReadinessReport Evaluate()
    {
        var allowed = new HashSet<string>(_config.Current.Cluster.AllowNodeLocal, StringComparer.OrdinalIgnoreCase);
        var errors = new List<string>();
        var warnings = new List<string>();

        var added = _services.GetService(typeof(IEnumerable<Models.WebClusterContract>)) as IEnumerable<Models.WebClusterContract> ?? [];
        foreach (var (contract, why) in SharedContracts.Concat(added.Where(c => c.Required).Select(c => (c.Contract, c.Why))))
        {
            if (NodeLocalImplementation(contract) is not { } local)
                continue;
            var message = $"{contract.Name} → {local}: {why}.";
            if (allowed.Contains(contract.Name)) warnings.Add(message + " (allowed by Cluster.AllowNodeLocal)");
            else errors.Add(message);
        }
        foreach (var (contract, why) in AdvisedContracts.Concat(added.Where(c => !c.Required).Select(c => (c.Contract, c.Why))))
        {
            // The built-in widget and dashboard defaults are in every app; they warn when something is first saved.
            if (_services.GetService(contract) is not IWebWarnOnFirstSave && NodeLocalImplementation(contract) is { } local)
                warnings.Add($"{contract.Name} → {local}: {why}.");
        }

        if (_services.GetService(typeof(IOutputCacheStore)) is { } outputStore && outputStore.GetType().Name.Contains("Memory", StringComparison.Ordinal))
            warnings.Add("IOutputCacheStore → in-memory: evicting a tag only clears this node's cached pages (register a shared IOutputCacheStore).");

        var keyManagement = (_services.GetService(typeof(IOptions<KeyManagementOptions>)) as IOptions<KeyManagementOptions>)?.Value;
        if (keyManagement?.XmlRepository is Microsoft.AspNetCore.DataProtection.Repositories.FileSystemXmlRepository fileRepository)
            warnings.Add($"DataProtection keys are in the folder '{fileRepository.Directory.FullName}': every node must mount the same folder (or use PersistKeysToCodeLogicStorage).");
        else if (keyManagement?.XmlRepository is null)
            errors.Add("DataProtection keys are not persisted to a shared repository: cookies, CSRF tokens, reset links and 2FA secrets made on one node cannot be read on another (call services.AddDataProtection().PersistKeysToCodeLogicStorage(connectionId) or another PersistKeysTo…() with storage every node shares).");

        var discriminator = (_services.GetService(typeof(IOptions<DataProtectionOptions>)) as IOptions<DataProtectionOptions>)?.Value.ApplicationDiscriminator;
        if (string.IsNullOrEmpty(discriminator)
            || string.Equals(discriminator.TrimEnd('/', '\\'), _environment.ContentRootPath.TrimEnd('/', '\\'), StringComparison.OrdinalIgnoreCase))
            warnings.Add("DataProtection has no explicit application name: nodes deployed to different paths cannot share keys (call SetApplicationName(…)).");

        CheckPartUploads(allowed, errors, warnings);
        if (_services.GetService(typeof(IWebBookingStore)) is not null && string.IsNullOrEmpty(_config.Current.Security.Audit.IpHashKey))
            warnings.Add("Security.Audit.IpHashKey is empty: each node, and each restart, applies the booking limits of an address separately.");

        return new ClusterReadinessReport(errors, warnings);
    }

    // Parts are files on disk. Only forms registered by now are seen.
    private void CheckPartUploads(HashSet<string> allowed, List<string> errors, List<string> warnings)
    {
        if (_services.GetService(typeof(WebFormRegistry)) is not WebFormRegistry forms
            || _services.GetService(typeof(WebFormDefinitionProvider)) is not WebFormDefinitionProvider definitions
            || !forms.All.Values.Any(type => TakesParts(definitions.Get(type))))
            return;

        if (_config.Current.Forms.PartUploadFolder is { Length: > 0 } folder)
            warnings.Add($"Uploads in parts wait in the folder '{folder}': every node must mount the same folder.");
        else
        {
            var message = $"{nameof(WebPartUploads)}: uploads in parts wait in this node's temporary folder, so a part or a form that reaches another node fails (set Forms.PartUploadFolder to a shared folder).";
            if (allowed.Contains(nameof(WebPartUploads))) warnings.Add(message + " (allowed by Cluster.AllowNodeLocal)");
            else errors.Add(message);
        }
        if (string.IsNullOrEmpty(_config.Current.Security.Audit.IpHashKey))
            warnings.Add("Security.Audit.IpHashKey is empty: each node, and each restart, counts a visitor's waiting uploads separately.");
    }

    private static bool TakesParts(WebFormDefinition definition) =>
        definition.Fields.Any(field => field.File?.InParts == true || (field.Repeater is { } items && TakesParts(items)));

    private string? NodeLocalImplementation(Type contract)
    {
        var instance = _services.GetService(contract);
        return instance is IWebNodeLocalStore or IWebDevelopmentStore ? instance.GetType().Name : null;
    }
}

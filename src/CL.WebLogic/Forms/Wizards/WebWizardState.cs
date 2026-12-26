using System.Security.Cryptography;
using System.Text.Json;
using CL.WebLogic.Forms.Rendering;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Primitives;

namespace CL.WebLogic.Forms.Wizards;

/// <summary>
/// Multi-step progress carried in a protected hidden field (no server state, works across a
/// cluster): the form id, the current step and the values of the completed steps.
/// </summary>
public sealed class WebWizardState
{
    /// <summary>Hidden field name of the state token.</summary>
    public const string TokenField = "__wl_wizard";

    /// <summary>Name of the "back" submit button.</summary>
    public const string BackField = "__wl_wizard_back";

    /// <summary>Hidden field name of the render options (<see cref="ProtectOptions"/>).</summary>
    public const string OptionsField = "__wl_wizard_options";

    private readonly IDataProtector _protector;
    private readonly IDataProtector _optionsProtector;
    private readonly TimeProvider _time;

    /// <summary>Creates the service.</summary>
    public WebWizardState(IDataProtectionProvider protection, TimeProvider? time = null)
    {
        _protector = (protection ?? throw new ArgumentNullException(nameof(protection))).CreateProtector("CL.WebLogic.Forms.Wizard.v1");
        _optionsProtector = protection.CreateProtector("CL.WebLogic.Forms.WizardOptions.v1");
        _time = time ?? TimeProvider.System;
    }

    /// <summary>
    /// Protects the state. <paramref name="owner"/> names who filled it in (the form service passes the tenant and the
    /// user): <see cref="Read"/> refuses the state for anyone else.
    /// </summary>
    public string Protect(string formId, int step, IReadOnlyDictionary<string, StringValues> values, string? owner = null)
    {
        var payload = new Payload
        {
            FormId = formId,
            Owner = owner ?? "",
            Step = step,
            ExpiresAt = _time.GetUtcNow().AddHours(8).ToUnixTimeSeconds(),
            Values = values.ToDictionary(v => v.Key, v => v.Value.Select(s => s ?? "").ToArray())
        };
        return _protector.Protect(JsonSerializer.Serialize(payload));
    }

    /// <summary>Reads the state; null when missing, tampered, expired, for another form or of another <paramref name="owner"/>.</summary>
    public (int Step, Dictionary<string, StringValues> Values)? Read(string formId, string? token, string? owner = null)
    {
        if (string.IsNullOrEmpty(token))
            return null;
        try
        {
            var payload = JsonSerializer.Deserialize<Payload>(_protector.Unprotect(token));
            if (payload is null || payload.FormId != formId || payload.Owner != (owner ?? "") || payload.ExpiresAt < _time.GetUtcNow().ToUnixTimeSeconds())
                return null;
            return (payload.Step, (payload.Values ?? []).ToDictionary(v => v.Key, v => new StringValues(v.Value), StringComparer.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Protects how the page rendered the wizard (<c>{form:id kit="…" class="…" …}</c>), so the steps the client swaps in
    /// look the same: the posted step no longer passes through the page's template. Null when there is nothing to keep.
    /// </summary>
    public string? ProtectOptions(string formId, WebFormRenderOptions? options) =>
        options is null || options == new WebFormRenderOptions() ? null
            : _optionsProtector.Protect(JsonSerializer.Serialize(new OptionsPayload(formId, options)));

    /// <summary>Reads the options; null when missing, tampered or of another form.</summary>
    public WebFormRenderOptions? ReadOptions(string formId, string? token)
    {
        if (string.IsNullOrEmpty(token))
            return null;
        try
        {
            var payload = JsonSerializer.Deserialize<OptionsPayload>(_optionsProtector.Unprotect(token));
            return payload?.FormId == formId ? payload.Options : null;
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException)
        {
            return null;
        }
    }

    private sealed record OptionsPayload(string FormId, WebFormRenderOptions Options);

    private sealed class Payload
    {
        public string FormId { get; set; } = "";

        public string Owner { get; set; } = "";

        public int Step { get; set; }

        public long ExpiresAt { get; set; }

        public Dictionary<string, string[]>? Values { get; set; }
    }
}

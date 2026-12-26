using CL.WebLogic.Forms.Models;
using CL.WebLogic.Forms.Providers;
using CL.WebLogic.Forms.Uploads;
using CL.WebLogic.Forms.Uploads.Parts;
using CL.WebLogic.Runtime.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;

namespace CL.WebLogic.Forms.Services;

public sealed partial class WebFormService
{
    /// <summary>
    /// The most distinct values of one field checked with an options provider per post. More is refused as an
    /// invalid choice, so a post cannot turn into thousands of provider (database) lookups.
    /// </summary>
    public const int MaxProviderValuesPerField = 100;

    /// <summary>
    /// <paramref name="values"/> plus an empty entry for every posted file name it lacks, so a repeater item that only
    /// posted a file is bound as an item and keeps its posted index.
    /// </summary>
    private static Dictionary<string, StringValues> WithFileKeys(Dictionary<string, StringValues> values, IFormFileCollection files)
    {
        if (files.Count == 0)
            return values;
        var bound = new Dictionary<string, StringValues>(values, StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
            bound.TryAdd(file.Name, StringValues.Empty);
        return bound;
    }

    /// <summary>
    /// The posted files plus those that arrived in parts before the form. They go through the same checks. This form takes
    /// them for itself first: from then on no part can be exchanged and no other form gets them (<see cref="WebPartClaims"/>).
    /// </summary>
    private async Task<IFormFileCollection> WithPartsAsync(WebRequestContext request, WebFormDefinition definition, IFormCollection form, bool back, WebFormErrors errors, CancellationToken cancellationToken)
    {
        var tickets = form.Where(p => p.Key.EndsWith(WebPartUploads.TicketSuffix, StringComparison.OrdinalIgnoreCase)).ToList();
        if (tickets.Count == 0 || request.GetService<WebPartUploads>() is not { } uploads)
            return form.Files;
        var claims = WebPartClaims.Of(request.HttpContext, uploads);
        claims.KeepAll |= back;
        var files = new FormFileCollection();
        files.AddRange(form.Files);
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (posted, values) in tickets)
        {
            var key = posted[..^WebPartUploads.TicketSuffix.Length];
            if (definition.FileField(key) is not { } field)
                continue;
            var rules = await RulesAsync(request, definition.Id, field, cancellationToken).ConfigureAwait(false);
            foreach (var ticket in values.Distinct(StringComparer.Ordinal).Take((int)Math.Min(Math.Max(0L, rules.MaxFiles) + 1, int.MaxValue))) // one too many is enough to say so; int.MaxValue means no limit
            {
                var upload = uploads.Open(request, ticket);
                if (upload is not null && !used.Add(upload.Id))
                    continue;
                if (upload is null || !string.Equals(upload.Form, definition.Id, StringComparison.OrdinalIgnoreCase) || !string.Equals(upload.Field, key, StringComparison.OrdinalIgnoreCase)
                    || await claims.TakeAsync(upload, errors, cancellationToken).ConfigureAwait(false) is not { } file)
                    errors.Add(key, _messages.Format("fileGone", field.Label));
                else
                    files.Add(file);
            }
        }
        return files;
    }

    /// <summary>The rules of a file field for this request (<see cref="IWebUploadRules"/>).</summary>
    internal static async ValueTask<WebFileRules> RulesAsync(WebRequestContext request, string formId, WebFieldDefinition field, CancellationToken cancellationToken)
    {
        var rules = field.File ?? new WebFileRules();
        return request.GetService<IWebUploadRules>() is { } adjust ? await adjust.ResolveAsync(request, formId, field, rules, cancellationToken).ConfigureAwait(false) : rules;
    }

    /// <summary>
    /// For the last wizard step: the show-when predicate without the file fields of earlier steps. Their files were
    /// checked on their own step and are not carried in the wizard state, so they must not fail "required" now.
    /// </summary>
    private static Func<string, bool> OnStepOrNotFile(WebFormDefinition definition, IReadOnlyCollection<WebFieldDefinition> stepFields, Func<string, bool> visible) => key =>
    {
        if (!visible(key))
            return false;
        var bracket = key.IndexOf('[', StringComparison.Ordinal);
        var root = definition.Field(bracket < 0 ? key : key[..bracket]);
        if (root is null || stepFields.Contains(root))
            return true;
        var field = bracket < 0 ? root : root.Repeater?.Field(key[(key.LastIndexOf("].", StringComparison.Ordinal) + 2)..]);
        return field?.Type != WebFieldType.File;
    };

    private async Task BindFilesAsync(WebRequestContext request, string formId, IEnumerable<WebFieldDefinition> fields, string prefix, IFormFileCollection files, object model,
        Func<string, bool> visible, IReadOnlyDictionary<string, StringValues> values, WebFormErrors errors, CancellationToken cancellationToken)
    {
        foreach (var field in fields)
        {
            var key = prefix + field.Name;
            if (field.Type == WebFieldType.File && visible(key) && !field.ReadOnly)
            {
                var rules = await RulesAsync(request, formId, field, cancellationToken).ConfigureAwait(false);
                await _uploads.BindAsync(field, key, files, model, errors, rules, cancellationToken).ConfigureAwait(false);
            }
            else if (field.Repeater is not null && field.Property.GetValue(model) is System.Collections.IList items)
            {
                // The binder made one item per posted index, in order: item i was posted as "{key}[{indexes[i]}]".
                var indexes = WebFormBinder.ItemIndexes(field, key, values, items.Count);
                for (var i = 0; i < items.Count; i++)
                {
                    if (items[i] is { } item)
                        await BindFilesAsync(request, formId, field.Repeater.Fields, $"{key}[{indexes[i]}].", files, item, visible, values, errors, cancellationToken).ConfigureAwait(false);
                }
            }
        }
    }

    // Repeaters recurse: their items' provider fields are posted as "{field}[{index}].{name}".
    // Autocomplete fields are choices too: a value the provider does not accept (another tenant's id) is refused.
    private async Task CheckProviderChoicesAsync(WebFormDefinition definition, IEnumerable<WebFieldDefinition> fields, IReadOnlyDictionary<string, StringValues> values,
        Func<string, bool> visible, WebRequestContext request, WebFormErrors errors, string prefix, CancellationToken cancellationToken)
    {
        foreach (var field in fields)
        {
            var key = prefix + field.Name;
            if (field.Repeater is not null && visible(key))
            {
                foreach (var index in WebFormBinder.RepeaterIndexes(field, key, values))
                    await CheckProviderChoicesAsync(definition, field.Repeater.Fields, values, visible, request, errors, $"{key}[{index}].", cancellationToken).ConfigureAwait(false);
                continue;
            }
            if (field.OptionsProvider is null || field.Options.Count > 0 || field.Type == WebFieldType.Text || field.ReadOnly || !visible(key) || errors.Has(key))
                continue;
            var provider = _options.Get(field.OptionsProvider);
            if (provider is null || !values.TryGetValue(key, out var posted))
                continue;

            // What the binder binds: the first value of a single-value field, every distinct value of a list.
            var candidates = (field.ElementType is null ? posted.Take(1) : posted)
                .Select(v => (v ?? "").Trim()).Where(v => v.Length > 0).Distinct(StringComparer.Ordinal).ToList();
            if (candidates.Count > MaxProviderValuesPerField)
            {
                errors.Add(key, _messages.Format("choice", field.Label));
                continue;
            }
            var context = new WebFormOptionsRequest { Identity = request.Identity, Security = request.Security, FormId = definition.Id, Field = field.Name };
            foreach (var value in candidates)
            {
                if (!await provider.IsValidAsync(value, context, cancellationToken).ConfigureAwait(false))
                {
                    errors.Add(key, _messages.Format("choice", field.Label));
                    break;
                }
            }
        }
    }
}

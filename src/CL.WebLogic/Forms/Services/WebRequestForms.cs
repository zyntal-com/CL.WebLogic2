using CL.WebLogic.Forms.Models;
using CL.WebLogic.Forms.Rendering;
using CL.WebLogic.Forms.Uploads.Parts;
using CL.WebLogic.Templates.Escaping;

namespace CL.WebLogic.Forms.Services;

/// <summary>Forms for the current request (<c>request.Forms</c>).</summary>
public sealed class WebRequestForms
{
    private readonly Runtime.Models.WebRequestContext _request;
    private readonly WebFormService _service;

    internal WebRequestForms(Runtime.Models.WebRequestContext request, WebFormService service)
    {
        _request = request;
        _service = service;
    }

    /// <summary>Binds and validates the posted form.</summary>
    public Task<WebFormSubmission<TModel>> BindAsync<TModel>(CancellationToken cancellationToken = default) =>
        _service.BindAsync<TModel>(_request, Token(cancellationToken));

    /// <summary>The form definition of <typeparamref name="TModel"/>.</summary>
    public WebFormDefinition Definition<TModel>() => _service.Definitions.Get<TModel>();

    /// <summary>Copies values between form models and entities (<see cref="WebFormMapper"/>).</summary>
    public WebFormMapper Mapper => _request.GetRequiredService<WebFormMapper>();

    /// <summary>Shows <paramref name="model"/>'s values when the form renders in this request (edit forms).</summary>
    public void Prefill<TModel>(TModel model) => _service.Prefill(_request.HttpContext, model);

    /// <summary>Renders the form (for page models; templates can use <c>{form:id}</c> instead).</summary>
    public async Task<WebHtml> RenderAsync<TModel>(WebFormRenderOptions? options = null, CancellationToken cancellationToken = default) =>
        new(await _service.RenderAsync(_request, _service.Definitions.Get<TModel>(), null, options, Token(cancellationToken)).ConfigureAwait(false));

    /// <summary>
    /// Where uploads of an <c>[WebFile(InParts = true)]</c> field start, for this visitor: the same address the rendered form
    /// carries, for a client that does not render the form. Whoever gets it may upload to the field, so hand it out only from
    /// a route with the form's own access rule.
    /// </summary>
    public string UploadAddress<TModel>(string field)
    {
        ArgumentException.ThrowIfNullOrEmpty(field);
        var definition = _service.Definitions.Get<TModel>();
        if (definition.FileField(field) is null)
            throw new ArgumentException($"'{field}' of form '{definition.Id}' is not a file field that takes uploads in parts.", nameof(field));
        return _request.GetRequiredService<WebPartUploads>().Address(_request.HttpContext, definition.Id, field);
    }

    private CancellationToken Token(CancellationToken cancellationToken) =>
        cancellationToken.CanBeCanceled ? cancellationToken : _request.HttpContext.RequestAborted;
}

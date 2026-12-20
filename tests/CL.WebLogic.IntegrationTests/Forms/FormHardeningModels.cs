using System.ComponentModel.DataAnnotations;
using CL.WebLogic.Forms.Attributes;
using CL.WebLogic.Forms.Models;
using CL.WebLogic.Forms.Providers;
using CL.WebLogic.Forms.Uploads;

namespace CL.WebLogic.IntegrationTests.Forms;

public sealed class DocumentsForm
{
    [WebRepeater(Min = 0, Max = 10)]
    public List<DocumentItem> Docs { get; set; } = [];
}

public sealed class DocumentItem
{
    public string? Title { get; set; }

    [WebFile(Extensions = ".txt")]
    public WebUploadedFile? File { get; set; }
}

public sealed class PickForm
{
    [WebField(WebFieldType.Autocomplete), WebOptions(Provider = "customers")]
    public string? Customer { get; set; }

    [WebField(WebFieldType.CheckboxList), WebOptions(Provider = "counted")]
    public List<string> Tags { get; set; } = [];
}

public sealed class FileWizardForm
{
    [WebStep("upload", Order = 1), Required, WebFile(Extensions = ".txt")]
    public WebUploadedFile? Document { get; set; }

    [WebStep("details", Order = 2), Required]
    public string? Title { get; set; }
}

public sealed class SameNameForm
{
    [WebOptions(Provider = "countries")]
    public string? Country { get; set; }

    [WebOptions(Provider = "staff")]
    public string? Owner { get; set; }

    [WebRepeater(Min = 1, Max = 3)]
    public List<SameNameItem> Items { get; set; } = [];
}

public sealed class SameNameItem
{
    [WebOptions(Provider = "regions")]
    public string? Country { get; set; }
}

/// <summary>Counts validity checks (one per provider lookup a post costs).</summary>
public sealed class CountingOptionsProvider : WebFormOptionsProvider
{
    private int _checks;

    public int Checks => Volatile.Read(ref _checks);

    public override string Name => "counted";

    public override bool AllowAnonymous => true;

    public override ValueTask<IReadOnlyList<WebFieldOption>> GetOptionsAsync(WebFormOptionsRequest request, CancellationToken cancellationToken) =>
        ValueTask.FromResult<IReadOnlyList<WebFieldOption>>([new WebFieldOption("a", "A"), new WebFieldOption("b", "B")]);

    public override ValueTask<bool> IsValidAsync(string value, WebFormOptionsRequest request, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _checks);
        return base.IsValidAsync(value, request, cancellationToken);
    }
}

using Microsoft.AspNetCore.Http;

namespace CL.WebLogic.Forms.Uploads.Parts;

/// <summary>A finished upload in parts, as the upload checks and the app see any posted file.</summary>
internal sealed class WebPartFormFile(WebPartTicket ticket, IReadOnlyList<string> parts) : IFormFile
{
    public string ContentType => "application/octet-stream";

    public string ContentDisposition => "";

    public IHeaderDictionary Headers { get; } = new HeaderDictionary();

    public long Length => ticket.Size;

    public string Name => ticket.Field;

    public string FileName => ticket.Name;

    public Stream OpenReadStream() => new WebPartStream(parts, ticket.PartBytes, ticket.Size);

    public void CopyTo(Stream target)
    {
        using var source = OpenReadStream();
        source.CopyTo(target);
    }

    public async Task CopyToAsync(Stream target, CancellationToken cancellationToken = default)
    {
        await using var source = OpenReadStream();
        await source.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
    }
}

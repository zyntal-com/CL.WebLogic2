namespace CL.WebLogic.Forms.Uploads.Parts;

/// <summary>
/// What an upload in parts is allowed to be. It travels with the client, protected, so no server state is needed besides
/// the parts on disk: any node that shares the folder can take the next part.
/// </summary>
/// <param name="Id">Random name of the upload's folder.</param>
/// <param name="Form">The form.</param>
/// <param name="Field">The field as posted, e.g. <c>Lines[0].Photo</c>.</param>
/// <param name="Name">The cleaned file name.</param>
/// <param name="Size">The file's size in bytes; the parts have to add up to it.</param>
/// <param name="PartBytes">The size of every part but the last.</param>
/// <param name="Owner">Who started it (user and tenant); nobody else can use the ticket.</param>
/// <param name="Expires">When it ends (UTC ticks).</param>
/// <param name="Visitor">Whose limit it counts against (a keyed hash).</param>
internal sealed record WebPartTicket(string Id, string Form, string Field, string Name, long Size, int PartBytes, string Owner, long Expires, string Visitor)
{
    /// <summary>How many parts there are.</summary>
    public int Count => (int)((Size + PartBytes - 1) / PartBytes);

    /// <summary>The exact length of part <paramref name="index"/>.</summary>
    public int LengthOf(int index) => (int)Math.Min(PartBytes, Size - (long)index * PartBytes);
}

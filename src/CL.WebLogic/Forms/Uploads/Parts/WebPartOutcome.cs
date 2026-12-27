namespace CL.WebLogic.Forms.Uploads.Parts;

/// <summary>What became of a part.</summary>
internal enum WebPartOutcome
{
    /// <summary>Not a part of this upload, or the upload is over.</summary>
    NotKept,

    /// <summary>It is here.</summary>
    Kept,

    /// <summary>The waiting uploads hold all the room there is; the part may be sent again later.</summary>
    NoRoom
}

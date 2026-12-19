namespace CL.WebLogic.Cms.Models;

/// <summary>Where an entry is in its life.</summary>
public enum WebCmsEntryStatus
{
    /// <summary>Never published; only editors and preview links see it.</summary>
    Draft,

    /// <summary>A revision is live.</summary>
    Published,

    /// <summary>Taken down after being published (its old URLs answer 404).</summary>
    Unpublished
}

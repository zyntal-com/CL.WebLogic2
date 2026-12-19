namespace CL.WebLogic.Runtime.Models;

/// <summary>
/// An exception that is not a bug: the exception boundary answers it with <see cref="StatusCode"/> (and the site's status
/// page) and logs a warning instead of an unhandled error. A null status means "unexpected": a 500 with an error log, as
/// for any other exception. Implemented by <c>WebDataException</c> (CodeLogic.WebLogic.Data); apps can implement it on
/// their own exceptions.
/// </summary>
public interface IWebHttpStatus
{
    /// <summary>The status to answer with (400–599), or null for an unexpected failure.</summary>
    int? StatusCode { get; }
}

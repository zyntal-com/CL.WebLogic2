using CL.Data.Errors;
using CL.WebLogic.Runtime.Models;
using CodeLogic.Core.Results;

namespace CL.WebLogic.Data.Services;

/// <summary>
/// A failed CL.Data operation in a WebLogic data store, with its <see cref="Error"/>. Failures that are not bugs answer
/// with a status of their own (<see cref="StatusCode"/>): an overloaded or unreachable database, a deadlock or a lock wait
/// is 503 (try again), a duplicate key 409, a value out of the column's range 400. A cancelled operation is never this
/// exception but an <see cref="OperationCanceledException"/> (see <see cref="WebDataDatabase.Failure"/>).
/// </summary>
public sealed class WebDataException : InvalidOperationException, IWebHttpStatus
{
    /// <summary>Creates the exception for <paramref name="error"/>.</summary>
    public WebDataException(string message, Error? error)
        : base(message)
    {
        Error = error;
    }

    /// <summary>The CL.Data error (null when the provider gave none).</summary>
    public Error? Error { get; }

    /// <summary>The CL.Data error code (<see cref="DataErrors"/>), or an empty string.</summary>
    public string Code => Error?.Code ?? string.Empty;

    /// <inheritdoc />
    public int? StatusCode => StatusFor(Code);

    /// <summary>The HTTP status for a CL.Data error code, or null when the failure is unexpected (500).</summary>
    public static int? StatusFor(string? code) => code switch
    {
        DataErrors.ValueOutOfRangeCode => 400,
        DataErrors.DuplicateKeyCode => 409,
        DataErrors.PoolExhaustedCode or DataErrors.UnavailableCode or DataErrors.TimeoutCode or DataErrors.LockTimeoutCode
            or DataErrors.CircuitOpenCode or DataErrors.NoHealthyNodeCode or DataErrors.DeadlockCode
            or DataErrors.TransactionAbortedCode => 503,
        _ => null
    };
}

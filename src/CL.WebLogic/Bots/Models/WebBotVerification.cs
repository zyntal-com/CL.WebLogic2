namespace CL.WebLogic.Bots.Models;

/// <summary>Result of checking that a request claiming to be a crawler comes from it.</summary>
public enum WebBotVerification
{
    /// <summary>Could not be decided (no published ranges or DNS, lookup timed out): treated as an ordinary visitor.</summary>
    Unknown,

    /// <summary>The address belongs to the crawler's operator (published ranges, reverse DNS or a verified signature).</summary>
    Verified,

    /// <summary>The address is not the operator's: the user agent is fake.</summary>
    Fake
}

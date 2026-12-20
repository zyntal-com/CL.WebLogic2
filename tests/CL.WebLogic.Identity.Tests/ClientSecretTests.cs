using CL.WebLogic.Identity.Models;

namespace CL.WebLogic.Identity.Tests;

public sealed class ClientSecretTests
{
    [Fact]
    public void A_malformed_stored_hash_never_matches_and_does_not_throw() // security audit LOW-07
    {
        var client = new WebOidcClient { ClientId = "c", SecretHashes = ["not base64url!", "c2hvcnQ"] }.AddSecret("the-real-secret-0123456789-0123456789");

        Assert.False(client.CheckSecret("anything"));
        Assert.True(client.CheckSecret("the-real-secret-0123456789-0123456789"));
    }
}

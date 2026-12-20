using CL.WebLogic.Identity.Models;
using CL.WebLogic.Identity.Stores;

namespace CL.WebLogic.Identity.Tests;

public sealed class FileSigningKeyStoreTests
{
    [Fact]
    public async Task Keys_are_saved_whole_and_readable_by_the_owner_only() // security audit LOW-06
    {
        var folder = Directory.CreateTempSubdirectory("wl-keys-");
        try
        {
            var path = Path.Combine(folder.FullName, "keys", "signing.json");
            using var store = new FileSigningKeyStore(path);
            var key = new WebSigningKeyRecord { KeyId = "k1", ProtectedPrivateKey = "x", PublicJwk = "{}", CreatedAt = DateTimeOffset.UnixEpoch, ActivatesAt = DateTimeOffset.UnixEpoch };

            await store.SaveAsync([key], default);
            await store.SaveAsync([key, key with { KeyId = "k2" }], default);

            Assert.Equal(["k1", "k2"], (await store.LoadAsync(default)).Select(k => k.KeyId));
            Assert.Equal(["signing.json"], Directory.GetFiles(Path.GetDirectoryName(path)!).Select(Path.GetFileName)); // no leftovers
            if (!OperatingSystem.IsWindows())
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}

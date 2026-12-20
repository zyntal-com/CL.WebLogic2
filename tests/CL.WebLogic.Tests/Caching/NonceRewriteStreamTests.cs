using System.Text;
using CL.WebLogic.Caching.Services;
using CL.WebLogic.Security.Headers;

namespace CL.WebLogic.Tests.Caching;

public sealed class NonceRewriteStreamTests
{
    private const string Old = "AAAAAAAAAAAAAAAAAAAAAA";
    private const string New = "BBBBBBBBBBBBBBBBBBBBBB";

    private static async Task<string> RewriteAsync(CspNonceProvider.NonceSwap? swap, params string[] writes)
    {
        using var output = new MemoryStream();
        var calls = 0;
        await using (var stream = new NonceRewriteStream(output, () => { calls++; return swap; }))
        {
            foreach (var write in writes)
                await stream.WriteAsync(Encoding.UTF8.GetBytes(write));
            await stream.FinishAsync(default);
        }
        Assert.True(calls <= 1);
        return Encoding.UTF8.GetString(output.ToArray());
    }

    [Fact]
    public async Task Every_occurrence_is_replaced_even_across_writes() // security audit MED-01
    {
        var swap = new CspNonceProvider.NonceSwap(Old, New);
        var page = "<script nonce=\"" + Old + "\">a</script><style nonce=\"" + Old + "\"></style>";
        var expected = page.Replace(Old, New, StringComparison.Ordinal);

        Assert.Equal(expected, await RewriteAsync(swap, page));
        // Split at every position, and byte by byte.
        for (var cut = 1; cut < page.Length; cut++)
            Assert.Equal(expected, await RewriteAsync(swap, page[..cut], page[cut..]));
        Assert.Equal(expected, await RewriteAsync(swap, [.. page.Select(c => c.ToString())]));
    }

    [Fact]
    public async Task Without_a_swap_the_bytes_pass_through()
    {
        var page = "<p>" + Old + "</p>";
        Assert.Equal(page, await RewriteAsync(null, page[..5], page[5..]));
        Assert.Equal("AAAA", await RewriteAsync(new CspNonceProvider.NonceSwap(Old, New), "AAAA")); // a short tail is kept, then written
    }
}

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CL.WebLogic.Forms.Models;
using CL.WebLogic.Forms.Uploads;
using CL.WebLogic.IntegrationTests.Realtime;
using CL.WebLogic.IntegrationTests.Security;
using CL.WebLogic.Ordering.Models;
using CL.WebLogic.Ordering.Services;
using CL.WebLogic.Realtime.Services;
using CL.WebLogic.Results;
using CL.WebLogic.Routing.Services;
using CL.WebLogic.Testing.Services;
using Microsoft.Extensions.DependencyInjection;

namespace CL.WebLogic.IntegrationTests.Ordering;

/// <summary>The server side of the kit's drop zone, drag lists and message forms, over real routes.</summary>
public sealed class KitHelperEndpointTests
{
    private const string Sse = "/_weblogic/realtime/sse";

    private static readonly byte[] Png =
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R',
        0, 0, 0, 4, 0, 0, 0, 4, 8, 6, 0, 0, 0
    ];

    private static readonly string[] Stored = ["1", "2", "3"];
    private static readonly string[] Mine = ["1", "2"];
    private static readonly string[] Conversation = ["ada", "bob"];

    private static Task<WebLogicTestHost> StartAsync() =>
        SecurityTestSite.StartAsync(web: web => web.AddContributor(new DelegateContributor(Routes), new() { Id = "tests.kit", Name = "Kit" }));

    private static void Routes(WebContributionBuilder b)
    {
        b.MapApi("/pictures", async (r, ct) =>
        {
            var files = await r.CheckUploadsAsync("pictures", new WebFileRules { ImagesOnly = true, Extensions = [".png"], MaxFiles = 2, MaxBytes = 1000 }, ct);
            return files.IsSuccess ? WebResult.Json(files.Value!.Select(f => new { f.FileName, f.DetectedType }).ToList()) : WebResult.Problem(files.Error);
        }, "POST");
        b.MapApi("/order", async (r, ct) =>
        {
            var body = await r.BindJsonAsync<WebDrop>(ct);
            if (!body.IsValid)
                return body.ToProblem();
            var order = WebDragOrder.Place(body.Model!, Stored, Mine);
            return order.IsSuccess ? WebResult.Json(order.Value) : WebResult.Problem(order.Error);
        }, "POST");
        b.MapApi("/reply", async (r, ct) =>
        {
            var message = await r.ReadMessageAsync(null, ct);
            if (!message.IsSuccess)
                return WebResult.Problem(message.Error);
            IReadOnlyCollection<string> people = message.Value!.Thread == "7" ? Conversation : [];
            var pushed = await r.PushMessageAsync(people, "app.message", new { message.Value.Thread, message.Value.Text }, ct);
            return pushed.IsSuccess ? WebResult.NoContent() : WebResult.Problem(pushed.Error);
        }, "POST");
    }

    private static async Task<HttpClient> SignedInAsync(WebLogicTestHost host, string user)
    {
        var client = host.CreateClient();
        await client.GetAsync("/signin?user=" + user);
        client.DefaultRequestHeaders.Add("X-CSRF-Token", await SecurityTestSite.GetCsrfTokenAsync(client));
        return client;
    }

    private static MultipartFormDataContent Files(string field, params (string Name, byte[] Content)[] files)
    {
        var body = new MultipartFormDataContent();
        foreach (var (name, content) in files)
        {
            var part = new ByteArrayContent(content);
            part.Headers.ContentType = new MediaTypeHeaderValue("image/png"); // the claim is not trusted
            body.Add(part, field, name);
        }
        return body;
    }

    [Fact]
    public async Task Loose_uploads_are_checked_by_count_size_and_content()
    {
        await using var host = await StartAsync();
        var ada = await SignedInAsync(host, "ada");

        var accepted = await ada.PostAsync("/pictures", Files("pictures", ("a.png", Png), ("..\\b.png", Png)));
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        var list = await accepted.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(["a.png", "b.png"], list.EnumerateArray().Select(f => f.GetProperty("fileName").GetString()!));

        foreach (var (body, words) in new (HttpContent, string)[]
        {
            (Files("pictures", ("a.png", Png), ("b.png", Png), ("c.png", Png)), "at most 2"),
            (Files("pictures", ("a.png", "<script>alert(1)</script>"u8.ToArray())), "does not match"),
            (Files("pictures", ("a.exe", Png)), "not an allowed file type"),
            (Files("pictures", ("a.png", [.. Png, .. new byte[1000]])), "larger than"),
            (Files("other", ("a.png", Png)), "choose a file"),
            (new StringContent("{}"), "choose a file")
        })
        {
            var response = await ada.PostAsync("/pictures", body);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Contains(words, await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Loose_uploads_need_a_signed_in_user_and_a_token()
    {
        await using var host = await StartAsync();
        var ada = host.CreateClient();
        await ada.GetAsync("/signin?user=ada");

        Assert.Equal(HttpStatusCode.Forbidden, (await ada.PostAsync("/pictures", Files("pictures", ("a.png", Png)))).StatusCode);
        // With a good token, so that only the sign-in requirement can refuse it.
        var anonymous = host.CreateClient();
        anonymous.DefaultRequestHeaders.Add("X-CSRF-Token", await SecurityTestSite.GetCsrfTokenAsync(anonymous));
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsync("/pictures", Files("pictures", ("a.png", Png)))).StatusCode);
    }

    [Fact]
    public async Task A_drop_is_bound_checked_and_placed()
    {
        await using var host = await StartAsync();
        var ada = await SignedInAsync(host, "ada");

        // As the kit sends it, with the item's own data.
        var moved = await ada.PostAsJsonAsync("/order", new { id = "2", kind = (string?)null, data = new { total = 5 }, from = "a", to = "a", index = 0, before = "1", order = new List<string> { "2", "1", "3" }, copy = false });
        Assert.Equal("213", string.Concat((await moved.Content.ReadFromJsonAsync<string[]>())!));

        var foreign = await ada.PostAsJsonAsync("/order", new { id = "3", index = 0, before = "1", order = new List<string> { "3", "1", "2" } });
        Assert.Equal(HttpStatusCode.Conflict, foreign.StatusCode);
        var broken = await ada.PostAsJsonAsync("/order", new { id = "2", index = 5, order = new List<string> { "2" } });
        Assert.Equal(HttpStatusCode.BadRequest, broken.StatusCode);
    }

    [Fact]
    public async Task A_reply_reaches_the_people_in_the_conversation_and_nobody_else()
    {
        await using var host = await StartAsync();
        var ada = await SignedInAsync(host, "ada");
        var bob = await SignedInAsync(host, "bob");
        var eve = await SignedInAsync(host, "eve");
        await using var bobs = await SseStream.OpenAsync(bob, Sse);
        await using var eves = await SseStream.OpenAsync(eve, Sse);
        await using var anonymous = await SseStream.OpenAsync(host.Client, Sse);

        // Eve is not in conversation 7, and nobody is in 8: one answer for both, nothing sent.
        foreach (var (client, thread) in new[] { (eve, "7"), (ada, "8") })
        {
            var refused = await client.PostAsync("/reply", new FormUrlEncodedContent(new Dictionary<string, string> { ["thread"] = thread, ["text"] = "Let me in" }));
            Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
            Assert.Contains("does not exist", await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }
        var empty = await ada.PostAsync("/reply", new FormUrlEncodedContent(new Dictionary<string, string> { ["thread"] = "7", ["text"] = "  " }));
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        foreach (var (text, words) in new[] { ("a\u0007b", "could not be read"), (new string('a', 100_000), "Write at most") })
        {
            var rejected = await ada.PostAsJsonAsync("/reply", new { thread = "7", text });
            Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
            Assert.Contains(words, await rejected.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }
        var sent = await ada.PostAsJsonAsync("/reply", new { thread = "7", text = "Hello\r\nBob" });
        Assert.Equal(HttpStatusCode.NoContent, sent.StatusCode);
        await host.Services.GetRequiredService<WebRealtimeHub>().PublishAsync("done", null, CL.WebLogic.Realtime.Models.WebRealtimeAudience.Public);

        var first = (await bobs.NextAsync())!.Value.Data;
        Assert.Equal("app.message", first.GetProperty("type").GetString());
        Assert.Equal("Hello\nBob", first.GetProperty("data").GetProperty("text").GetString());
        Assert.Equal(["done"], await eves.TypesUntilAsync("done"));
        Assert.Equal(["done"], await anonymous.TypesUntilAsync("done"));
    }
}

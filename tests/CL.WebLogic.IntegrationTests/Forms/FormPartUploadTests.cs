using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using CL.WebLogic.Configuration.Models;
using CL.WebLogic.Configuration.Services;
using CL.WebLogic.Forms.Attributes;
using CL.WebLogic.Forms.Models;
using CL.WebLogic.Forms.Uploads;
using CL.WebLogic.Forms.Uploads.Parts;
using Microsoft.Extensions.DependencyInjection;
using CL.WebLogic.Hosting.Services;
using CL.WebLogic.Results;
using CL.WebLogic.Runtime.Models;
using CL.WebLogic.Routing;
using CL.WebLogic.Routing.Models;
using CL.WebLogic.Routing.Services;
using CL.WebLogic.Testing.Services;
using CL.WebLogic.IntegrationTests.Security;

namespace CL.WebLogic.IntegrationTests.Forms;

[WebForm(Id = "film", AntiBot = false)]
public sealed class FilmForm
{
    [WebFile(InParts = true, Extensions = ".pdf,.png", MaxBytes = 1024 * 1024, MaxFiles = 2, MaxTotalBytes = 1200 * 1024)]
    public List<WebUploadedFile> Films { get; set; } = [];

    [WebFile(Extensions = ".pdf")]
    public WebUploadedFile? Plain { get; set; }

    [WebRepeater(Max = 3)]
    public List<FilmScene> Scenes { get; set; } = [];

    [System.ComponentModel.DataAnnotations.Required]
    public string? Title { get; set; }
}

public sealed class FilmScene
{
    [WebFile(InParts = true, Extensions = ".pdf")]
    public WebUploadedFile? Script { get; set; }
}

/// <summary>A form only admins get to see.</summary>
[WebForm(Id = "reel", AntiBot = false)]
public sealed class ReelForm
{
    [WebFile(InParts = true, Extensions = ".pdf")]
    public WebUploadedFile? Reel { get; set; }
}

/// <summary>Uploads in parts: the same rules as any upload, and nothing taken on trust from the client.</summary>
public sealed class FormPartUploadTests : IDisposable
{
    private const int PartBytes = 65536;
    private readonly string _folder = Directory.CreateTempSubdirectory("wl-parts-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <summary>What happens while the form's handler is at work, between reading a file twice.</summary>
    private Func<Task>? _meanwhile;

    private Task<WebLogicTestHost> StartAsync(Action<WebLogicConfig>? configure = null, Action<WebLogicBuilder>? builder = null) => FormsTestSite.StartAsync(config =>
    {
        config.Forms.UploadPartBytes = PartBytes;
        config.Forms.PartUploadFolder = _folder;
        configure?.Invoke(config);
    }, web =>
    {
        builder?.Invoke(web);
        web.AddForm<FilmForm>().AddForm<ReelForm>().AddContributor(new DelegateContributor(b =>
    {
        b.MapPage("/film", async (r, ct) => WebResult.Html((await r.Forms.RenderAsync<FilmForm>(cancellationToken: ct)).Html)).AllowAnonymous();
        b.MapPage("/admin/reel", async (r, ct) => WebResult.Html((await r.Forms.RenderAsync<ReelForm>(cancellationToken: ct)).Html)).RequireGroups("admin");
        b.MapApi("/admin/reel-address", (r, _) => ValueTask.FromResult<WebResult>(WebResult.Text(r.Forms.UploadAddress<ReelForm>("Reel")))).RequireGroups("admin");
        b.MapApi("/film", async (r, ct) =>
        {
            var submission = await r.Forms.BindAsync<FilmForm>(ct);
            if (!submission.IsValid)
                return submission.Invalid();
            if (submission.Model.Title == "broken")
                throw new InvalidOperationException("The handler failed.");
            if (submission.Model.Title == "taken")
                return submission.AddError("Title", "Somebody has this title.").Invalid();
            var hashes = new List<string>();
            foreach (var file in submission.Model.Films.Concat(submission.Model.Scenes.Select(s => s.Script).OfType<WebUploadedFile>()))
            {
                await using var stream = file.OpenReadStream();
                hashes.Add($"{file.FileName}|{file.DetectedType}|{Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, ct))}");
            }
            if (Interlocked.Exchange(ref _meanwhile, null) is { } meanwhile)
            {
                await meanwhile();
                foreach (var file in submission.Model.Films)
                {
                    await using var again = file.OpenReadStream();
                    hashes.Add(Convert.ToHexStringLower(await SHA256.HashDataAsync(again, ct)));
                }
            }
            return FormResult.Success(data: new { hashes });
        }, "POST").AllowAnonymous();
    }), new WebContributorDescriptor { Id = "tests.film", Name = "Film" });
    });

    private static byte[] Pdf(int size)
    {
        var bytes = RandomNumberGenerator.GetBytes(size);
        "%PDF-1.7"u8.CopyTo(bytes);
        return bytes;
    }

    private static async Task<HttpRequestMessage> RequestAsync(HttpClient client, HttpMethod method, string url, HttpContent? content = null, string? ticket = null)
    {
        var request = FormsTestSite.AsClient(new HttpRequestMessage(method, url) { Content = content });
        var page = await client.GetStringAsync("/film");
        request.Headers.Add("X-CSRF-Token", FormsTestSite.HiddenFields(page).Single(f => f.Key.Contains("csrf", StringComparison.Ordinal)).Value);
        if (ticket is not null)
            request.Headers.Add("X-WebLogic-Upload", ticket);
        return request;
    }

    private static async Task<(HttpStatusCode Status, JsonElement Json)> SendAsync(HttpClient client, HttpMethod method, string url, HttpContent? content = null, string? ticket = null)
    {
        using var response = await client.SendAsync(await RequestAsync(client, method, url, content, ticket));
        var text = await response.Content.ReadAsStringAsync();
        return (response.StatusCode, text.Length == 0 ? default : JsonElement.Parse(text));
    }

    /// <summary>The address the rendered form carries, for any field of it.</summary>
    private static async Task<string> AddressAsync(HttpClient client, string field = "Films", string form = "film")
    {
        var given = System.Text.RegularExpressions.Regex.Match(await client.GetStringAsync("/film"), "data-wl-upload=\"[^\"?]*\\?grant=([^\"]+)\"").Groups[1].Value;
        return $"/_weblogic/forms/{form}/upload/{Uri.EscapeDataString(field)}?grant={given}";
    }

    private static async Task<(HttpStatusCode Status, JsonElement Json)> BeginAsync(HttpClient client, string name, long size, string field = "Films", string form = "film") =>
        await SendAsync(client, HttpMethod.Post, await AddressAsync(client, field, form), JsonContent.Create(new { name, size }));

    private static Task<(HttpStatusCode Status, JsonElement Json)> PartAsync(HttpClient client, string ticket, int index, byte[] file, int? length = null)
    {
        var from = index * PartBytes;
        var part = new ByteArrayContent(file, from, length ?? Math.Min(PartBytes, file.Length - from));
        part.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        return SendAsync(client, HttpMethod.Post, $"/_weblogic/forms/upload-parts/{index}", new MultipartFormDataContent { { part, "part", "part" } }, ticket);
    }

    /// <summary>Sends every part, the last one first: the order must not matter.</summary>
    private static async Task<string> UploadAsync(HttpClient client, string name, byte[] file, string field = "Films")
    {
        var (status, json) = await BeginAsync(client, name, file.Length, field);
        Assert.Equal(HttpStatusCode.OK, status);
        var ticket = json.GetProperty("ticket").GetString()!;
        for (var i = json.GetProperty("parts").GetInt32() - 1; i >= 0; i--)
            Assert.Equal(HttpStatusCode.NoContent, (await PartAsync(client, ticket, i, file)).Status);
        return ticket;
    }

    private static async Task<(HttpStatusCode Status, JsonElement Json)> SubmitAsync(HttpClient client, params (string Key, string Value)[] fields)
    {
        var content = FormsTestSite.Post(await client.GetStringAsync("/film"), fields);
        return await SendAsync(client, HttpMethod.Post, "/film", content);
    }

    private static string Error(JsonElement json, string field) => json.GetProperty("errors").GetProperty(field)[0].GetString()!;

    [Fact]
    public async Task A_file_in_parts_arrives_whole_and_is_removed_after_the_form_is_taken()
    {
        await using var host = await StartAsync();
        var file = Pdf(PartBytes * 3 + 17);
        var ticket = await UploadAsync(host.Client, "../a film.pdf", file);

        var (status, json) = await SubmitAsync(host.Client, ("Title", "Sea"), ("Films__parts", ticket));

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal($"a film.pdf|application/pdf|{Convert.ToHexStringLower(SHA256.HashData(file))}", json.GetProperty("data").GetProperty("hashes")[0].GetString());
        await WaitForAsync(() => Directory.GetDirectories(_folder).Length == 0);
        Assert.Equal("Films: the upload is not complete or has expired. Choose the file again.", Error((await SubmitAsync(host.Client, ("Title", "Sea"), ("Films__parts", ticket))).Json, "Films"));
    }

    [Fact]
    public async Task A_refused_form_keeps_the_file_for_the_next_try()
    {
        await using var host = await StartAsync();
        var ticket = await UploadAsync(host.Client, "a.pdf", Pdf(100));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await SubmitAsync(host.Client, ("Films__parts", ticket))).Status);
        Assert.Equal(HttpStatusCode.OK, (await SubmitAsync(host.Client, ("Title", "Sea"), ("Films__parts", ticket))).Status);
    }

    [Fact]
    public async Task Fields_in_repeaters_take_parts_too()
    {
        await using var host = await StartAsync();
        var ticket = await UploadAsync(host.Client, "scene.pdf", Pdf(200), "Scenes[2].Script");

        var (status, json) = await SubmitAsync(host.Client, ("Title", "Sea"), ("Scenes[2].Script__parts", ticket));

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.StartsWith("scene.pdf|application/pdf|", json.GetProperty("data").GetProperty("hashes")[0].GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_state_tells_what_is_missing_after_a_lost_connection()
    {
        await using var host = await StartAsync();
        var file = Pdf(PartBytes * 3);
        var ticket = (await BeginAsync(host.Client, "a.pdf", file.Length)).Json.GetProperty("ticket").GetString()!;
        await PartAsync(host.Client, ticket, 0, file);
        await PartAsync(host.Client, ticket, 2, file);

        var state = (await SendAsync(host.Client, HttpMethod.Get, "/_weblogic/forms/upload-parts", ticket: ticket)).Json;
        Assert.Equal([0, 2], state.GetProperty("received").EnumerateArray().Select(i => i.GetInt32()));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await SubmitAsync(host.Client, ("Title", "Sea"), ("Films__parts", ticket))).Status);

        await SendAsync(host.Client, HttpMethod.Post, "/_weblogic/forms/upload-parts/cancel", ticket: ticket);
        Assert.Equal(HttpStatusCode.Gone, (await PartAsync(host.Client, ticket, 1, file)).Status);
        Assert.Empty(Directory.GetDirectories(_folder));
    }

    [Theory]
    [InlineData("run.exe", 10, "Films: run.exe is not an allowed file type.")]
    [InlineData("big.pdf", 1024 * 1024 + 1, "Films: big.pdf is larger than 1 MB.")]
    public async Task Name_and_size_are_refused_before_a_byte_is_sent(string name, long size, string message)
    {
        await using var host = await StartAsync();
        var (status, json) = await BeginAsync(host.Client, name, size);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
        Assert.Equal(message, json.GetProperty("title").GetString());
        Assert.False(Directory.Exists(_folder) && Directory.GetDirectories(_folder).Length > 0);
    }

    [Fact]
    public async Task Disguised_content_is_refused_with_the_first_part()
    {
        await using var host = await StartAsync();
        var file = Pdf(PartBytes * 4);
        "MZ\u0000\u0000\u0000\u0000\u0000\u0000"u8.CopyTo(file);
        var ticket = (await BeginAsync(host.Client, "a.pdf", file.Length)).Json.GetProperty("ticket").GetString()!;

        var (status, json) = await PartAsync(host.Client, ticket, 0, file);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
        Assert.Equal("Films: the content of a.pdf does not match its type.", json.GetProperty("title").GetString());
        Assert.Empty(Directory.GetDirectories(_folder));
    }

    [Fact]
    public async Task Replacing_the_first_part_afterwards_does_not_get_past_the_check()
    {
        await using var host = await StartAsync();
        var file = Pdf(PartBytes * 2);
        var ticket = await UploadAsync(host.Client, "a.pdf", file);
        var part = Directory.GetFiles(Directory.GetDirectories(_folder).Single(), "0").Single();
        var bytes = await File.ReadAllBytesAsync(part);
        "MZ\u0000\u0000\u0000\u0000\u0000\u0000"u8.CopyTo(bytes);
        await File.WriteAllBytesAsync(part, bytes);

        Assert.Equal("Films: the content of a.pdf does not match its type.", Error((await SubmitAsync(host.Client, ("Title", "Sea"), ("Films__parts", ticket))).Json, "Films"));
    }

    [Fact]
    public async Task Count_and_total_size_hold_for_parts_and_posted_files_together()
    {
        await using var host = await StartAsync();
        var tickets = new List<string>();
        for (var i = 0; i < 3; i++)
            tickets.Add(await UploadAsync(host.Client, $"{i}.pdf", Pdf(100)));
        Assert.Equal("Films: upload at most 2 files.", Error((await SubmitAsync(host.Client, ("Title", "Sea"), ("Films__parts", tickets[0]), ("Films__parts", tickets[1]), ("Films__parts", tickets[2]))).Json, "Films"));

        var (one, two) = (await UploadAsync(host.Client, "x.pdf", Pdf(700 * 1024)), await UploadAsync(host.Client, "y.pdf", Pdf(700 * 1024)));
        Assert.Contains("together are larger", Error((await SubmitAsync(host.Client, ("Title", "Sea"), ("Films__parts", one), ("Films__parts", two))).Json, "Films"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Only_the_one_who_started_it_and_only_for_that_field()
    {
        await using var host = await StartAsync();
        var file = Pdf(100);
        var ticket = await UploadAsync(host.Client, "a.pdf", file);

        Assert.Equal(HttpStatusCode.Gone, (await PartAsync(host.Client, ticket[..^4] + "AAAA", 0, file)).Status);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await SubmitAsync(host.Client, ("Title", "Sea"), ("Scenes[0].Script__parts", ticket))).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await BeginAsync(host.Client, "a.pdf", 10, "Plain")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await BeginAsync(host.Client, "a.pdf", 10, "Title")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await BeginAsync(host.Client, "a.pdf", 10, form: "avatar")).Status);
    }

    [Theory]
    [InlineData(0, 10)]      // too short
    [InlineData(5, PartBytes)] // no such part
    public async Task Parts_have_to_be_exactly_what_was_announced(int index, int length)
    {
        await using var host = await StartAsync();
        var ticket = (await BeginAsync(host.Client, "a.pdf", PartBytes * 2)).Json.GetProperty("ticket").GetString()!;
        Assert.Equal(HttpStatusCode.BadRequest, (await PartAsync(host.Client, ticket, index, Pdf(PartBytes * 8), length)).Status);
    }

    [Fact]
    public async Task Starting_without_sending_takes_no_room_from_others()
    {
        await using var host = await StartAsync(config => config.Forms.PartUploadMaxWaitingBytes = 1536 * 1024);
        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.OK, (await BeginAsync(host.Client, $"nothing{i}.pdf", 1024 * 1024)).Status);

        await UploadAsync(host.Client, "real.pdf", Pdf(1024 * 1024));
    }

    [Fact]
    public async Task A_part_that_finds_no_room_waits_for_it()
    {
        await using var host = await StartAsync(config => config.Forms.PartUploadMaxWaitingBytes = 1536 * 1024);
        var file = Pdf(1024 * 1024);
        var first = (await BeginAsync(host.Client, "a.pdf", file.Length)).Json.GetProperty("ticket").GetString()!;
        var second = (await BeginAsync(host.Client, "b.pdf", file.Length)).Json.GetProperty("ticket").GetString()!;
        for (var i = 0; i < 16; i++)
            Assert.Equal(HttpStatusCode.NoContent, (await PartAsync(host.Client, first, i, file)).Status);
        for (var i = 0; i < 8; i++)
            Assert.Equal(HttpStatusCode.NoContent, (await PartAsync(host.Client, second, i, file)).Status);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await PartAsync(host.Client, second, 8, file)).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await PartAsync(host.Client, second, 7, file)).Status); // here already: no more room needed

        await SendAsync(host.Client, HttpMethod.Post, "/_weblogic/forms/upload-parts/cancel", ticket: first);
        Assert.Equal(HttpStatusCode.NoContent, (await PartAsync(host.Client, second, 8, file)).Status);
    }

    [Fact]
    public async Task Parts_sent_at_once_do_not_get_past_the_limit()
    {
        await using var host = await StartAsync(config => config.Forms.PartUploadMaxWaitingBytes = 1024 * 1024);
        var file = Pdf(1024 * 1024);
        var tickets = new List<string>();
        for (var i = 0; i < 2; i++)
            tickets.Add((await BeginAsync(host.Client, $"{i}.pdf", file.Length)).Json.GetProperty("ticket").GetString()!);

        await Task.WhenAll(tickets.SelectMany(t => Enumerable.Range(0, 16).Select(i => PartAsync(host.Client, t, i, file))));

        Assert.InRange(Directory.GetFiles(_folder, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length), 1, 1024 * 1024);
    }

    [Fact]
    public async Task Waiting_uploads_cannot_fill_the_disk()
    {
        await using var host = await StartAsync(config => config.Forms.PartUploadMaxWaitingBytes = 1536 * 1024);
        await UploadAsync(host.Client, "a.pdf", Pdf(1024 * 1024));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await BeginAsync(host.Client, "b.pdf", 1024 * 1024)).Status);

        Directory.SetLastWriteTimeUtc(Directory.GetDirectories(_folder).Single(), DateTime.UtcNow.AddDays(-2)); // forgotten long ago
        Assert.Equal(HttpStatusCode.OK, (await BeginAsync(host.Client, "b.pdf", 1024 * 1024)).Status);
        Assert.Single(Directory.GetDirectories(_folder));
    }

    [Fact]
    public async Task The_field_tells_the_client_where_and_how_much()
    {
        await using var host = await StartAsync();
        var html = await host.Client.GetStringAsync("/film");
        var films = WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Match(html, "<input type=\"file\"[^>]*name=\"Films\"[^>]*>").Value);
        Assert.Matches(" data-wl-upload=\"/_weblogic/forms/film/upload/Films\\?grant=[A-Za-z0-9_-]+\" data-wl-max-files=\"2\" data-wl-max-bytes=\"1048576\" data-wl-max-total=\"1228800\">$", films);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "name=\"Plain\"[^>]*>"), m => !m.Value.Contains("data-wl-upload", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Folders_that_are_not_ours_are_left_alone_whatever_their_age()
    {
        await using var host = await StartAsync();
        string[] others = ["family-photos", "0123456789abcdef0123456789abcdef-12", "2020-05"];
        foreach (var name in others)
        {
            var folder = Directory.CreateDirectory(Path.Combine(_folder, name)).FullName;
            await File.WriteAllTextAsync(Path.Combine(folder, "keep.txt"), "x");
            Directory.SetLastWriteTimeUtc(folder, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        }
        Assert.Equal(HttpStatusCode.OK, (await BeginAsync(host.Client, "a.pdf", 100)).Status);

        // And in a folder of ours that is over, only what we put there.
        var ours = Directory.GetDirectories(_folder).Single(d => !others.Contains(Path.GetFileName(d)));
        await File.WriteAllTextAsync(Path.Combine(ours, "notes.txt"), "x");
        Directory.SetLastWriteTimeUtc(ours, DateTime.UtcNow.AddDays(-2));
        Assert.Equal(HttpStatusCode.OK, (await BeginAsync(host.Client, "b.pdf", 100)).Status);

        Assert.All(others, name => Assert.True(File.Exists(Path.Combine(_folder, name, "keep.txt"))));
        Assert.Single(Directory.GetFiles(_folder, "notes.txt", SearchOption.AllDirectories));
    }

    [Theory]
    [InlineData("Scenes[__index__].Script")]
    [InlineData("Scenes[].Script")]
    [InlineData("Scenes[-1].Script")]
    [InlineData("Scenes[12345].Script")]
    public async Task A_row_that_the_form_would_not_read_is_refused_at_the_start(string field)
    {
        await using var host = await StartAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await BeginAsync(host.Client, "a.pdf", 10, field)).Status);
    }

    [Fact]
    public async Task While_a_form_has_the_file_nobody_can_exchange_cancel_or_use_it()
    {
        await using var host = await StartAsync();
        var file = Pdf(PartBytes + 100);
        var ticket = await UploadAsync(host.Client, "a.pdf", file);
        (HttpStatusCode Part, HttpStatusCode State, HttpStatusCode Form, string Message) seen = default;
        _meanwhile = async () =>
        {
            seen.Part = (await PartAsync(host.Client, ticket, 0, Pdf(PartBytes + 100))).Status;
            seen.State = (await SendAsync(host.Client, HttpMethod.Get, "/_weblogic/forms/upload-parts", ticket: ticket)).Status;
            await SendAsync(host.Client, HttpMethod.Post, "/_weblogic/forms/upload-parts/cancel", ticket: ticket);
            var (status, json) = await SubmitAsync(host.Client, ("Title", "Second"), ("Films__parts", ticket));
            (seen.Form, seen.Message) = (status, status == HttpStatusCode.UnprocessableEntity ? Error(json, "Films") : "");
        };

        var (first, answer) = await SubmitAsync(host.Client, ("Title", "First"), ("Films__parts", ticket));

        Assert.Equal((HttpStatusCode.Gone, HttpStatusCode.Gone, HttpStatusCode.UnprocessableEntity, "Films: the upload is not complete or has expired. Choose the file again."), seen);
        Assert.Equal(HttpStatusCode.OK, first);
        var hashes = answer.GetProperty("data").GetProperty("hashes");
        Assert.EndsWith(hashes[1].GetString()!, hashes[0].GetString()!, StringComparison.Ordinal);
        await WaitForAsync(() => Directory.GetDirectories(_folder).Length == 0);
    }

    [Fact]
    public async Task Of_forms_sent_at_the_same_moment_one_gets_the_file()
    {
        await using var host = await StartAsync();
        var ticket = await UploadAsync(host.Client, "a.pdf", Pdf(PartBytes * 2));
        var answers = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => SubmitAsync(host.Client, ("Title", $"No. {i}"), ("Films__parts", ticket))));
        Assert.Single(answers, a => a.Status == HttpStatusCode.OK);
        Assert.Equal(7, answers.Count(a => a.Status == HttpStatusCode.UnprocessableEntity));
    }

    [Theory]
    [InlineData("taken", HttpStatusCode.UnprocessableEntity)] // refused by the handler
    [InlineData("broken", HttpStatusCode.InternalServerError)]
    public async Task A_file_is_free_again_when_its_form_came_to_nothing(string title, HttpStatusCode status)
    {
        await using var host = await StartAsync();
        var ticket = await UploadAsync(host.Client, "a.pdf", Pdf(100));
        Assert.Equal(status, (await SubmitAsync(host.Client, ("Title", title), ("Films__parts", ticket))).Status);
        Assert.Equal(HttpStatusCode.OK, (await SubmitAsync(host.Client, ("Title", "Sea"), ("Films__parts", ticket))).Status);
    }

    [Fact]
    public async Task A_plain_post_refused_with_a_redirect_keeps_the_file()
    {
        await using var host = await StartAsync();
        var ticket = await UploadAsync(host.Client, "a.pdf", Pdf(100));
        using var post = new HttpRequestMessage(HttpMethod.Post, "/film") { Content = FormsTestSite.Post(await host.Client.GetStringAsync("/film"), ("Films__parts", ticket)) };
        post.Headers.Referrer = new Uri(host.Client.BaseAddress!, "/film");
        post.Headers.Add("Accept", "text/html");
        using var response = await host.Client.SendAsync(post);
        Assert.NotEqual(HttpStatusCode.UnprocessableEntity, response.StatusCode); // the redirect, or the page it leads to

        Assert.Equal(HttpStatusCode.OK, (await SubmitAsync(host.Client, ("Title", "Sea"), ("Films__parts", ticket))).Status);
    }

    [Fact]
    public async Task The_same_ticket_twice_in_a_form_is_one_file()
    {
        await using var host = await StartAsync();
        var ticket = await UploadAsync(host.Client, "a.pdf", Pdf(100));
        var (status, json) = await SubmitAsync(host.Client, ("Title", "Sea"), ("Films__parts", ticket), ("Films__parts", ticket), ("Films__parts", ticket));
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(1, json.GetProperty("data").GetProperty("hashes").GetArrayLength());
    }

    private sealed class MoreFiles : IWebUploadRules
    {
        public ValueTask<WebFileRules> ResolveAsync(WebRequestContext request, string formId, WebFieldDefinition field, WebFileRules declared, CancellationToken cancellationToken) =>
            ValueTask.FromResult(field.Name == "Films" ? declared with { MaxFiles = 4 } : declared);
    }

    [Theory]
    [InlineData(4, HttpStatusCode.OK)]
    [InlineData(6, HttpStatusCode.UnprocessableEntity)]
    public async Task The_number_of_files_follows_the_rules_of_the_request(int count, HttpStatusCode expected)
    {
        await using var host = await StartAsync(builder: web => web.UseUploadRules<MoreFiles>());
        var fields = new List<(string, string)> { ("Title", "Sea") };
        for (var i = 0; i < count; i++)
            fields.Add(("Films__parts", await UploadAsync(host.Client, $"{i}.pdf", Pdf(100))));

        var (status, json) = await SubmitAsync(host.Client, [.. fields]);

        Assert.Equal(expected, status);
        if (status == HttpStatusCode.OK)
            Assert.Equal(count, json.GetProperty("data").GetProperty("hashes").GetArrayLength());
        else
            Assert.Equal("Films: upload at most 4 files.", Error(json, "Films"));
    }

    [Fact]
    public async Task One_visitor_cannot_take_all_the_room()
    {
        await using var host = await StartAsync(config =>
        {
            config.Security.ForwardedHeaders.Enabled = true;
            config.Security.ForwardedHeaders.TrustedProxies.Add("127.0.0.1");
            config.Security.ForwardedHeaders.TrustedProxies.Add("::1");
            config.Forms.PartUploadMaxWaitingBytes = 10 * 1024 * 1024;
            config.Forms.PartUploadMaxWaitingBytesPerVisitor = 1536 * 1024;
        });
        async Task<HttpStatusCode> From(string address)
        {
            using var request = await RequestAsync(host.Client, HttpMethod.Post, await AddressAsync(host.Client), JsonContent.Create(new { name = "a.pdf", size = 1024 * 1024 }));
            request.Headers.Add("X-Forwarded-For", address);
            using var response = await host.Client.SendAsync(request);
            return response.StatusCode;
        }

        Assert.Equal(HttpStatusCode.OK, await From("203.0.113.9"));
        Assert.Equal(HttpStatusCode.TooManyRequests, await From("203.0.113.9"));
        Assert.Equal(HttpStatusCode.OK, await From("203.0.113.10"));
        Assert.Equal(HttpStatusCode.OK, await From("2001:db8:1:2::1"));
        Assert.Equal(HttpStatusCode.TooManyRequests, await From("2001:db8:1:2:ffff::2")); // the same subscriber
    }

    [Fact]
    public async Task One_file_always_fits_a_visitors_limit()
    {
        await using var host = await StartAsync(config => config.Forms.PartUploadMaxWaitingBytesPerVisitor = 1000);
        Assert.Equal(HttpStatusCode.OK, (await BeginAsync(host.Client, "a.pdf", 1024 * 1024)).Status);
    }

    [Fact]
    public async Task A_reservation_nobody_goes_on_with_is_dropped_soon_but_a_finished_file_waits()
    {
        await using var host = await StartAsync();
        await BeginAsync(host.Client, "empty.pdf", 1000);
        var empty = Directory.GetDirectories(_folder).Single();
        var ticket = await UploadAsync(host.Client, "whole.pdf", Pdf(PartBytes + 5));
        foreach (var folder in Directory.GetDirectories(_folder))
            Directory.SetLastWriteTimeUtc(folder, DateTime.UtcNow.AddMinutes(-45));

        await BeginAsync(host.Client, "next.pdf", 1000);

        Assert.False(Directory.Exists(empty));
        Assert.Equal(HttpStatusCode.OK, (await SubmitAsync(host.Client, ("Title", "Sea"), ("Films__parts", ticket))).Status);
    }

    [Fact]
    public async Task Many_starts_at_once_do_not_get_past_the_limit()
    {
        await using var host = await StartAsync(config => config.Forms.PartUploadMaxWaitingPerVisitor = 2);
        for (var i = 0; i < 40; i++) // slows the counting down, as a busy site does
            Directory.CreateDirectory(Path.Combine(_folder, $"other-{i}"));
        var page = await host.Client.GetStringAsync("/film");
        var token = FormsTestSite.HiddenFields(page).Single(f => f.Key.Contains("csrf", StringComparison.Ordinal)).Value;
        var address = await AddressAsync(host.Client);
        var answers = await Task.WhenAll(Enumerable.Range(0, 30).Select(async _ =>
        {
            using var request = FormsTestSite.AsClient(new HttpRequestMessage(HttpMethod.Post, address) { Content = JsonContent.Create(new { name = "a.pdf", size = 1024 * 1024 }) });
            request.Headers.Add("X-CSRF-Token", token);
            using var response = await host.Client.SendAsync(request);
            return response.StatusCode;
        }));
        Assert.Equal(2, answers.Count(a => a == HttpStatusCode.OK));
    }

    [Fact]
    public async Task Cancelling_while_parts_arrive_leaves_nothing_and_breaks_nothing()
    {
        await using var host = await StartAsync();
        var file = Pdf(PartBytes * 8);
        var statuses = new List<HttpStatusCode>();
        for (var round = 0; round < 12; round++)
        {
            var ticket = (await BeginAsync(host.Client, "a.pdf", file.Length)).Json.GetProperty("ticket").GetString()!;
            var parts = Enumerable.Range(0, 8).Select(i => PartAsync(host.Client, ticket, i, file)).ToList();
            await Task.Delay(round);
            statuses.Add((await SendAsync(host.Client, HttpMethod.Post, "/_weblogic/forms/upload-parts/cancel", ticket: ticket)).Status);
            statuses.AddRange((await Task.WhenAll(parts)).Select(p => p.Status));
        }
        Assert.All(statuses, s => Assert.True(s is HttpStatusCode.NoContent or HttpStatusCode.Gone, s.ToString()));
        await WaitForAsync(() => Directory.GetDirectories(_folder).Length == 0);
    }

    [Fact]
    public async Task A_cancelled_upload_is_over_even_while_a_file_in_it_is_open()
    {
        await using var host = await StartAsync(config => config.Forms.PartUploadMaxWaitingBytes = 1024 * 1024);
        var file = Pdf(1024 * 1024);
        var ticket = (await BeginAsync(host.Client, "a.pdf", file.Length)).Json.GetProperty("ticket").GetString()!;
        await PartAsync(host.Client, ticket, 0, file);
        await using (File.Open(Path.Combine(Directory.GetDirectories(_folder).Single(), "0"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await SendAsync(host.Client, HttpMethod.Post, "/_weblogic/forms/upload-parts/cancel", ticket: ticket);
            Assert.Equal(HttpStatusCode.Gone, (await PartAsync(host.Client, ticket, 1, file)).Status);
            Assert.Equal(HttpStatusCode.OK, (await BeginAsync(host.Client, "b.pdf", file.Length)).Status); // its room is free
        }
    }

    [Theory]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("{\"name\":\"a.pdf\",\"size\":\"x\"}")]
    [InlineData("{\"name\":\"a.pdf\",\"size\":1e99}")]
    [InlineData("{\"size\":10}")]
    public async Task A_start_that_makes_no_sense_is_the_visitors_mistake(string body)
    {
        await using var host = await StartAsync();
        var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(host.Client, HttpMethod.Post, await AddressAsync(host.Client), content)).Status);
    }

    private sealed class Unlimited : IWebUploadRules
    {
        public ValueTask<WebFileRules> ResolveAsync(WebRequestContext request, string formId, WebFieldDefinition field, WebFileRules declared, CancellationToken cancellationToken) =>
            ValueTask.FromResult(declared with { MaxFiles = int.MaxValue });
    }

    [Fact]
    public async Task No_limit_on_the_number_of_files_does_not_drop_them()
    {
        await using var host = await StartAsync(builder: web => web.UseUploadRules<Unlimited>());
        var ticket = await UploadAsync(host.Client, "a.pdf", Pdf(100));

        var (status, json) = await SubmitAsync(host.Client, ("Title", "Sea"), ("Films__parts", ticket));

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(1, json.GetProperty("data").GetProperty("hashes").GetArrayLength());
    }

    [Theory]
    [InlineData(0, 10, HttpStatusCode.BadRequest)]          // not a part
    [InlineData(1, PartBytes, HttpStatusCode.NoContent)]    // a part that is here already
    public async Task A_request_that_brings_nothing_new_does_not_keep_a_reservation(int index, int length, HttpStatusCode expected)
    {
        await using var host = await StartAsync();
        var file = Pdf(PartBytes * 3);
        var ticket = (await BeginAsync(host.Client, "a.pdf", file.Length)).Json.GetProperty("ticket").GetString()!;
        await PartAsync(host.Client, ticket, 1, file);
        var folder = Directory.GetDirectories(_folder).Single();
        Directory.SetLastWriteTimeUtc(folder, DateTime.UtcNow.AddMinutes(-45));

        Assert.Equal(expected, (await PartAsync(host.Client, ticket, index, file, length)).Status);
        await BeginAsync(host.Client, "b.pdf", 100);

        Assert.False(Directory.Exists(folder));
    }

    [Fact]
    public async Task A_new_part_keeps_the_upload_alive()
    {
        await using var host = await StartAsync();
        var file = Pdf(PartBytes * 3);
        var ticket = (await BeginAsync(host.Client, "a.pdf", file.Length)).Json.GetProperty("ticket").GetString()!;
        var folder = Directory.GetDirectories(_folder).Single();
        Directory.SetLastWriteTimeUtc(folder, DateTime.UtcNow.AddMinutes(-25));

        await PartAsync(host.Client, ticket, 0, file);

        Assert.True(Directory.GetLastWriteTimeUtc(folder) > DateTime.UtcNow.AddMinutes(-5));
    }

    [Fact]
    public async Task What_is_over_is_deleted_at_startup_without_a_new_upload()
    {
        var old = Directory.CreateDirectory(Path.Combine(_folder, $"{new string('a', 32)}-100-{new string('b', 16)}.parts")).FullName;
        await File.WriteAllTextAsync(Path.Combine(old, "0"), "x");
        Directory.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-2));

        await using var host = await StartAsync();

        await WaitForAsync(() => !Directory.Exists(old));
    }

    [Fact]
    public async Task The_default_folder_is_the_applications_own_and_private()
    {
        await using var host = await StartAsync(config => config.Forms.PartUploadFolder = "");
        var folder = host.Services.GetRequiredService<WebPartUploads>().Folder;
        Assert.Matches("^weblogic-uploads-[0-9a-f]{12}$", Path.GetFileName(folder));
        var before = Directory.Exists(folder) ? Directory.GetDirectories(folder) : [];
        var ticket = await UploadAsync(host.Client, "a.pdf", Pdf(100));
        var upload = Directory.GetDirectories(folder).Except(before).Single();

        if (!OperatingSystem.IsWindows())
        {
            const UnixFileMode ReadWrite = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            Assert.Equal(ReadWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(folder));
            Assert.Equal(ReadWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(upload));
            Assert.Equal(ReadWrite, File.GetUnixFileMode(Path.Combine(upload, "0")));
        }
        await SendAsync(host.Client, HttpMethod.Post, "/_weblogic/forms/upload-parts/cancel", ticket: ticket);
    }

    [Theory]
    [InlineData(false, "", "", 1, 1)]
    [InlineData(true, "", "key", 0, 1)]  // allowed by Cluster.AllowNodeLocal
    [InlineData(false, "shared", "key", 0, 1)]
    public async Task Cluster_mode_knows_that_parts_are_files_on_this_node(bool allowed, string folder, string key, int errors, int minimumWarnings)
    {
        await using var host = await StartAsync(config =>
        {
            config.Forms.PartUploadFolder = folder.Length == 0 ? "" : _folder;
            config.Security.Audit.IpHashKey = key;
            if (allowed)
                config.Cluster.AllowNodeLocal.Add("WebPartUploads");
        });

        var report = host.Services.GetRequiredService<ClusterReadinessCheck>().Evaluate();

        Assert.Equal(errors, report.Errors.Count(e => e.Contains("uploads in parts", StringComparison.Ordinal)));
        Assert.True(report.Warnings.Concat(report.Errors).Count(m => m.Contains("ploads in parts", StringComparison.Ordinal)) >= minimumWarnings);
        Assert.Equal(key.Length == 0, report.Warnings.Any(w => w.Contains("IpHashKey", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Reading_nothing_from_an_upload_gives_nothing()
    {
        var part = Path.Combine(_folder, "0");
        await File.WriteAllTextAsync(part, "hello");
        await using var stream = new WebPartStream([part], 10, 5);

        Assert.Equal(0, stream.Read([], 0, 0));
        Assert.Equal(0, stream.Read(Span<byte>.Empty));
        Assert.Equal(0, await stream.ReadAsync(Memory<byte>.Empty));
#pragma warning disable CA1835 // the array overload is a path of its own and must answer 0 too
        Assert.Equal(0, await stream.ReadAsync([], 0, 0));
#pragma warning restore CA1835
        Assert.Equal(5, await stream.ReadAsync(new byte[10]));
    }

    [Fact]
    public async Task A_part_size_raised_while_running_waits_for_the_restart()
    {
        await using var host = await StartAsync();
        host.Services.GetRequiredService<WebLogicConfigHolder>().Current.Forms.UploadPartBytes = PartBytes * 4;
        var file = Pdf(PartBytes * 3);

        var (status, json) = await BeginAsync(host.Client, "a.pdf", file.Length);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(PartBytes, json.GetProperty("partBytes").GetInt32());
        Assert.Equal(HttpStatusCode.NoContent, (await PartAsync(host.Client, json.GetProperty("ticket").GetString()!, 0, file)).Status);
    }

    [Fact]
    public async Task One_visitor_has_only_so_many_uploads_waiting()
    {
        await using var host = await StartAsync(config => config.Forms.PartUploadMaxWaitingPerVisitor = 2);
        var ticket = await UploadAsync(host.Client, "a.pdf", Pdf(100));
        Assert.Equal(HttpStatusCode.OK, (await BeginAsync(host.Client, "b.pdf", 100)).Status);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await BeginAsync(host.Client, "c.pdf", 100)).Status);

        await SendAsync(host.Client, HttpMethod.Post, "/_weblogic/forms/upload-parts/cancel", ticket: ticket);
        Assert.Equal(HttpStatusCode.OK, (await BeginAsync(host.Client, "c.pdf", 100)).Status);
    }

    [Fact]
    public async Task A_reservation_for_which_nothing_came_lasts_only_minutes()
    {
        await using var host = await StartAsync();
        await BeginAsync(host.Client, "empty.pdf", 1000);
        var empty = Directory.GetDirectories(_folder).Single();
        var file = Pdf(PartBytes * 2);
        await PartAsync(host.Client, (await BeginAsync(host.Client, "half.pdf", file.Length)).Json.GetProperty("ticket").GetString()!, 0, file);
        var half = Directory.GetDirectories(_folder).Single(d => d != empty);
        foreach (var folder in new[] { empty, half })
            Directory.SetLastWriteTimeUtc(folder, DateTime.UtcNow.AddMinutes(-10));

        await BeginAsync(host.Client, "next.pdf", 1000);

        Assert.False(Directory.Exists(empty));
        Assert.True(Directory.Exists(half));
    }

    /// <summary>A part on a slow line: the first half goes, the rest when the test says so.</summary>
    private sealed class SlowContent(byte[] bytes, Task rest) : HttpContent
    {
        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            await stream.WriteAsync(bytes.AsMemory(0, bytes.Length / 2));
            await stream.FlushAsync();
            await rest;
            await stream.WriteAsync(bytes.AsMemory(bytes.Length / 2));
        }

        protected override bool TryComputeLength(out long length)
        {
            length = bytes.Length;
            return true;
        }
    }

    [Fact]
    public async Task A_first_part_still_on_its_way_keeps_the_reservation()
    {
        await using var host = await StartAsync();
        var file = Pdf(PartBytes);
        var ticket = (await BeginAsync(host.Client, "a.pdf", file.Length)).Json.GetProperty("ticket").GetString()!;
        var folder = Directory.GetDirectories(_folder).Single();
        var multipart = new MultipartFormDataContent { { new ByteArrayContent(file), "part", "part" } };
        var go = new TaskCompletionSource();
        var body = new SlowContent(await multipart.ReadAsByteArrayAsync(), go.Task);
        body.Headers.ContentType = multipart.Headers.ContentType;
        using var request = await RequestAsync(host.Client, HttpMethod.Post, "/_weblogic/forms/upload-parts/0", body, ticket);
        var sending = host.Client.SendAsync(request);
        await WaitForAsync(() => Directory.GetFiles(folder, "*.tmp").Length == 1);
        Directory.SetLastWriteTimeUtc(folder, DateTime.UtcNow.AddMinutes(-10));

        await BeginAsync(host.Client, "next.pdf", 1000);
        var kept = Directory.Exists(folder);
        go.SetResult();

        using var response = await sending;
        Assert.True(kept);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(Directory.GetFiles(folder, "*.tmp"));
    }

    [Fact]
    public async Task A_cancelled_request_takes_no_upload()
    {
        await using var host = await StartAsync();
        var ticket = await UploadAsync(host.Client, "a.pdf", Pdf(100));
        var name = Path.GetFileNameWithoutExtension(Directory.GetDirectories(_folder).Single()).Split('-');
        var upload = new WebPartTicket(name[0], "film", "Films", "a.pdf", 100, PartBytes, "", 0, name[2]);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => host.Services.GetRequiredService<WebPartUploads>().TakeAsync(upload, new CancellationToken(true)));

        Assert.Equal(HttpStatusCode.OK, (await SubmitAsync(host.Client, ("Title", "Sea"), ("Films__parts", ticket))).Status);
    }

    private static async Task<HttpStatusCode> StartAtAsync(HttpClient client, string address) =>
        (await SendAsync(client, HttpMethod.Post, address, JsonContent.Create(new { name = "a.pdf", size = 100 }))).Status;

    private static async Task<string> RenderedAddressAsync(HttpClient client, string page) =>
        WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Match(await client.GetStringAsync(page), "data-wl-upload=\"([^\"]+)\"").Groups[1].Value);

    [Fact]
    public async Task A_form_on_a_protected_page_takes_uploads_only_from_those_who_got_it()
    {
        await using var host = await StartAsync();
        const string Bare = "/_weblogic/forms/reel/upload/Reel";
        var publicGrant = (await AddressAsync(host.Client)).Split("?grant=")[1];
        Assert.Equal(HttpStatusCode.Forbidden, await StartAtAsync(host.Client, Bare));
        Assert.Equal(HttpStatusCode.Forbidden, await StartAtAsync(host.Client, $"{Bare}?grant={publicGrant}")); // another form's
        Assert.Equal(HttpStatusCode.Forbidden, await StartAtAsync(host.Client, $"{Bare}?grant=nonsense"));

        await host.Client.GetStringAsync("/signin?user=boss&groups=admin");
        var rendered = await RenderedAddressAsync(host.Client, "/admin/reel");
        var asked = await host.Client.GetStringAsync("/admin/reel-address");
        Assert.Equal(HttpStatusCode.OK, await StartAtAsync(host.Client, rendered));
        Assert.Equal(HttpStatusCode.OK, await StartAtAsync(host.Client, asked));

        await host.Client.GetStringAsync("/signin?user=somebody");
        Assert.Equal(HttpStatusCode.Forbidden, await StartAtAsync(host.Client, rendered));
        await host.Client.GetStringAsync("/signout");
        Assert.Equal(HttpStatusCode.Forbidden, await StartAtAsync(host.Client, rendered));
        Assert.Equal(2, Directory.GetDirectories(_folder).Length); // the refused ones left nothing
    }

    [Fact]
    public async Task The_address_of_a_public_form_still_works_after_signing_in()
    {
        await using var host = await StartAsync();
        var address = await AddressAsync(host.Client);
        await host.Client.GetStringAsync("/signin?user=late");
        Assert.Equal(HttpStatusCode.OK, await StartAtAsync(host.Client, address));
    }

    private static async Task WaitForAsync(Func<bool> done)
    {
        for (var i = 0; i < 50 && !done(); i++)
            await Task.Delay(20);
        Assert.True(done());
    }
}

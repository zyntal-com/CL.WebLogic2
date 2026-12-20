using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using CL.WebLogic.Forms.Models;
using CL.WebLogic.Forms.Providers;
using CL.WebLogic.Hosting.Services;
using CL.WebLogic.Results;
using CL.WebLogic.Routing.Models;
using CL.WebLogic.Routing.Services;
using CL.WebLogic.Testing.Services;
using Microsoft.Extensions.DependencyInjection;

namespace CL.WebLogic.IntegrationTests.Forms;

/// <summary>Regression tests for the forms audit: paths, repeater indexes, provider checks, wizard files, options access.</summary>
public sealed class FormHardeningTests
{
    private static Task<WebLogicTestHost> StartAsync(Action<WebLogicBuilder>? more = null) => FormsTestSite.StartAsync(builder: web =>
    {
        web.AddForm<DocumentsForm>()
           .AddForm<PickForm>()
           .AddForm<FileWizardForm>()
           .AddForm<SameNameForm>()
           .AddFormOptions("customers", [new WebFieldOption("c1", "Contoso")])
           .AddFormOptions("regions", [new WebFieldOption("north", "North")])
           .AddContributor(new DelegateContributor(Routes), new WebContributorDescriptor { Id = "tests.forms.hardening", Name = "Forms hardening" });
        more?.Invoke(web);
    });

    private static void Routes(WebContributionBuilder b)
    {
        b.MapPage("/{page}/x", async (r, ct) => WebResult.Html((await r.Forms.RenderAsync<ContactForm>(cancellationToken: ct)).Html)).AllowAnonymous();
        b.MapPage("/{page}/x", async (r, ct) =>
        {
            var submission = await r.Forms.BindAsync<ContactForm>(ct);
            return submission.IsValid ? FormResult.Success("Saved.") : submission.Invalid();
        }, "POST").AllowAnonymous();

        Form<DocumentsForm>(b, "/docs", s => new { docs = s.Model.Docs.Select(d => new { d.Title, file = d.File?.FileName }) });
        Form<PickForm>(b, "/pick", s => new { s.Model.Customer, s.Model.Tags });
        Form<SameNameForm>(b, "/same", _ => null);
        b.MapPage("/wizard", async (r, ct) => WebResult.Html((await r.Forms.RenderAsync<FileWizardForm>(cancellationToken: ct)).Html)).AllowAnonymous();
        b.MapApi("/wizard", async (r, ct) =>
        {
            var submission = await r.Forms.BindAsync<FileWizardForm>(ct);
            if (!submission.IsComplete || !submission.IsValid)
                return submission.Continue();
            return FormResult.Success(data: new { submission.Model.Title });
        }, "POST").AllowAnonymous();
    }

    private static void Form<T>(WebContributionBuilder b, string path, Func<WebFormSubmission<T>, object?> data) where T : class, new()
    {
        b.MapPage(path, async (r, ct) => WebResult.Html((await r.Forms.RenderAsync<T>(cancellationToken: ct)).Html)).AllowAnonymous();
        b.MapApi(path, async (r, ct) =>
        {
            var submission = await r.Forms.BindAsync<T>(ct);
            return submission.IsValid ? FormResult.Success(data: data(submission)) : submission.Invalid();
        }, "POST").AllowAnonymous();
    }

    private static async Task<(HttpStatusCode Status, JsonElement Json)> PostAsync(WebLogicTestHost host, string path, HttpContent content)
    {
        var response = await host.Client.SendAsync(FormsTestSite.AsClient(new HttpRequestMessage(HttpMethod.Post, path) { Content = content }));
        return (response.StatusCode, await response.Content.ReadFromJsonAsync<JsonElement>());
    }

    private static MultipartFormDataContent Multipart(string page, params (string Key, string Value)[] fields)
    {
        var multipart = new MultipartFormDataContent();
        foreach (var (key, value) in FormsTestSite.HiddenFields(page))
            multipart.Add(new StringContent(value), key);
        foreach (var (key, value) in fields)
            multipart.Add(new StringContent(value), key);
        return multipart;
    }

    private static void AddFile(MultipartFormDataContent multipart, string name, string fileName, string text)
    {
        var file = new ByteArrayContent(Encoding.UTF8.GetBytes(text));
        file.Headers.ContentType = new MediaTypeHeaderValue("text/plain");
        multipart.Add(file, name, fileName);
    }

    [Theory]
    [InlineData("/%5Cevil.example/x")]
    [InlineData("/caf%C3%A9/x")]
    public async Task Default_action_and_success_redirect_use_the_escaped_path(string path)
    {
        await using var host = await StartAsync();

        var page = await host.Client.GetStringAsync(path);
        Assert.Contains($"action=\"{path}\"", page);

        var response = await host.Client.PostAsync(path, FormsTestSite.Post(page, ("Name", "Ada"), ("Email", "ada@example.com")));
        Assert.Equal(HttpStatusCode.SeeOther, response.StatusCode);
        Assert.Equal(path, response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task Repeater_files_stay_on_their_posted_items()
    {
        await using var host = await StartAsync();
        var page = await host.Client.GetStringAsync("/docs");
        var multipart = Multipart(page, ("Docs[3].Title", "first"));
        AddFile(multipart, "Docs[3].File", "first.txt", "one");
        AddFile(multipart, "Docs[7].File", "second.txt", "two"); // an item that only posted a file

        var (status, json) = await PostAsync(host, "/docs", multipart);

        Assert.Equal(HttpStatusCode.OK, status);
        var docs = json.GetProperty("data").GetProperty("docs").EnumerateArray().ToList();
        Assert.Equal(2, docs.Count);
        Assert.Equal("first", docs[0].GetProperty("title").GetString());
        Assert.Equal("first.txt", docs[0].GetProperty("file").GetString());
        Assert.Equal("second.txt", docs[1].GetProperty("file").GetString());
    }

    [Fact]
    public async Task Repeater_upload_errors_use_the_posted_index()
    {
        await using var host = await StartAsync();
        var page = await host.Client.GetStringAsync("/docs");
        var multipart = Multipart(page, ("Docs[2].Title", "a"), ("Docs[5].Title", "b"));
        var file = new ByteArrayContent([0x4D, 0x5A, 0x90, 0x00]);
        multipart.Add(file, "Docs[5].File", "evil.txt");

        var (status, json) = await PostAsync(host, "/docs", multipart);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
        Assert.True(json.GetProperty("errors").TryGetProperty("Docs[5].File", out _), json.GetProperty("errors").ToString());
    }

    [Theory]
    [InlineData("c1", HttpStatusCode.OK)]
    [InlineData("c999", HttpStatusCode.UnprocessableEntity)]
    public async Task Autocomplete_values_are_checked_by_the_provider(string customer, HttpStatusCode expected)
    {
        await using var host = await StartAsync();
        var page = await host.Client.GetStringAsync("/pick");

        var (status, json) = await PostAsync(host, "/pick", FormsTestSite.Post(page, ("Customer", customer)));

        Assert.Equal(expected, status);
        if (expected != HttpStatusCode.OK)
            Assert.True(json.GetProperty("errors").TryGetProperty("Customer", out _));
    }

    [Fact]
    public async Task Provider_checks_are_deduplicated_and_capped()
    {
        var counted = new CountingOptionsProvider();
        await using var host = await StartAsync(web => web.Services.AddSingleton<IWebFormOptionsProvider>(counted));
        var page = await host.Client.GetStringAsync("/pick");

        var (status, _) = await PostAsync(host, "/pick", FormsTestSite.Post(page, [.. Enumerable.Repeat(("Tags", "a"), 300)]));
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(1, counted.Checks);

        (status, _) = await PostAsync(host, "/pick", FormsTestSite.Post(page, [.. Enumerable.Range(0, 500).Select(i => ("Tags", "v" + i))]));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
        Assert.Equal(1, counted.Checks); // refused before any lookup
    }

    [Fact]
    public async Task Wizard_completes_when_an_earlier_step_had_a_required_file()
    {
        await using var host = await StartAsync();
        var page = await host.Client.GetStringAsync("/wizard");
        var first = Multipart(page);
        AddFile(first, "Document", "doc.txt", "hello");
        var (status, json) = await PostAsync(host, "/wizard", first);
        Assert.Equal(HttpStatusCode.OK, status);
        var stepHtml = json.GetProperty("commands")[0].GetProperty("html").GetString()!;
        Assert.Contains("name=\"Title\"", stepHtml);

        var second = FormsTestSite.Post(stepHtml, ("Title", "Report"));
        (status, json) = await PostAsync(host, "/wizard", second);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("Report", json.GetProperty("data").GetProperty("title").GetString());
    }

    [Fact]
    public async Task Rendered_options_follow_the_provider_access_rule_and_repeater_fields_keep_their_own()
    {
        await using var host = await StartAsync();

        var html = await host.Client.GetStringAsync("/same");

        Assert.Contains("<option value=\"dk\">Denmark</option>", html);
        Assert.DoesNotContain("value=\"u1\"", html); // "staff" needs a signed-in caller, like its endpoint
        var items = html[html.IndexOf("data-wl-repeater-items", StringComparison.Ordinal)..];
        Assert.Contains("<option value=\"north\">North</option>", items);
        Assert.DoesNotContain("Denmark", items);
    }
}

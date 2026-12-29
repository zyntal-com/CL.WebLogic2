using CL.WebLogic.IntegrationTests.Auth;
using CL.WebLogic.Results;
using CL.WebLogic.Routing.Models;
using CL.WebLogic.Routing.Services;
using CL.WebLogic.Testing.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CL.WebLogic.IntegrationTests.Client;

/// <summary>GET forms, filter forms and the way back from an old sign-in, in a real browser.</summary>
public sealed class FilterAndReauthBrowserTests
{
    private const string Layout = """
        <!doctype html><html><head><title>{model:title}</title>{weblogic_scripts}</head>
        <body><main data-wl-shell data-wl-layout="test">{renderbody}</main></body></html>
        """;

    private const string Search = """
        {layout:layouts/test}<h1>search</h1><p id="got">{model:query}</p>
        <form id="find" method="get" action="/search" data-wl-form><input name="q" id="q"><button>Find</button></form>
        <form id="filter" method="get" action="/search" data-wl-filter><input name="name" id="name" value="{query:name}">
        <select name="room" id="room"><option value="">All</option><option value="hall">Hall</option></select>
        <input type="hidden" name="empty" value=""></form>
        <button id="delete" data-wl-action="/account/api/delete">Delete</button>
        <form id="upload" method="post" action="/account/api/delete" data-wl-form><input type="file" name="file" id="file"><button>Send</button></form>
        """;

    [Fact]
    public async Task Get_forms_navigate_filters_keep_focus_and_an_old_sign_in_goes_to_the_login_page()
    {
        var browser = ClientRuntimeTests.FindBrowser();
        if (browser is null)
            return; // no Chrome/Edge on this machine; CI provides one

        var clock = new ManualTimeProvider(DateTimeOffset.UtcNow);
        await using var host = await AuthTestSite.StartAsync(
            config => config.Client.RedirectOnReauthentication = true,
            web => web.AddContributor(new DelegateContributor(b =>
            {
                b.MapPage("/search", (r, _) => ValueTask.FromResult<WebResult>(WebResult.Page("templates/search",
                    new { title = "search " + r.HttpContext.Request.QueryString.Value, query = r.HttpContext.Request.QueryString.Value }))).AllowAnonymous();
                b.MapPage("/login", (r, _) => ValueTask.FromResult<WebResult>(WebResult.Page("templates/login",
                    new { title = "login " + r.GetQuery("reauth") + " " + r.GetQuery("returnUrl") }))).AllowAnonymous();
                b.MapApi("/account/api/delete", (_, _) => ValueTask.FromResult<WebResult>(WebResult.Text("ok")), "POST")
                    .RequireRecentSignIn(TimeSpan.FromMinutes(5));
            }), new WebContributorDescriptor { Id = "tests.filter", Name = "Filter" }),
            new WebLogicTestHostOptions
            {
                EnvironmentName = "Development",
                ConfigureServices = s => s.Replace(ServiceDescriptor.Singleton<TimeProvider>(clock))
            });
        await AuthTestSite.CreateUserAsync(host);
        host.WriteContentFile("theme/layouts/test.html", Layout);
        host.WriteContentFile("theme/templates/search.html", Search);
        host.WriteContentFile("theme/templates/login.html", "{layout:layouts/test}<h1>login</h1>");

        await using var chrome = await ChromeDevTools.LaunchAsync(browser);
        var target = await chrome.SendAsync("Target.createTarget", new { url = "about:blank" });
        var session = (await chrome.SendAsync("Target.attachToTarget", new { targetId = target.GetProperty("targetId").GetString(), flatten = true }))
            .GetProperty("sessionId").GetString()!;

        async Task<string> EvaluateAsync(string expression) => (await chrome.EvaluateAsync(session, "String(" + expression + ")")).GetString() ?? "";

        async Task WaitForAsync(string expression)
        {
            for (var i = 0; i < 120; i++)
            {
                if (await EvaluateAsync(expression) == "true")
                    return;
                await Task.Delay(100);
            }
            Assert.Fail($"Never true: {expression}. At {await EvaluateAsync("location.href")}: {await EvaluateAsync("document.body.innerText")}");
        }

        async Task OpenAsync()
        {
            await chrome.SendAsync("Page.navigate", new { url = new Uri(host.BaseAddress, "/search").ToString() }, session);
            await WaitForAsync("!!window.WebLogic && location.pathname === '/search' && !!document.getElementById('find')");
            await Task.Delay(300);
            await EvaluateAsync("window.marker = 'same document'");
        }

        // A GET form with data-wl-form goes to the page that answers it.
        await OpenAsync();
        await EvaluateAsync("(document.getElementById('q').value = 'lamp', document.querySelector('#find button').click())");
        await WaitForAsync("location.search === '?q=lamp' && document.getElementById('got').textContent === '?q=lamp'");
        Assert.Equal("same document", await EvaluateAsync("window.marker"));

        // A select of a filter form navigates, without the empty fields, and keeps the focus.
        await EvaluateAsync("(document.getElementById('room').focus(), document.getElementById('room').value = 'hall', "
            + "document.getElementById('room').dispatchEvent(new Event('change', { bubbles: true })))");
        await WaitForAsync("location.search === '?room=hall' && document.getElementById('got').textContent === '?room=hall'");
        await WaitForAsync("document.activeElement.id === 'room'");
        Assert.Equal("same document", await EvaluateAsync("window.marker"));

        // So does submitting it, with the caret where it was.
        await EvaluateAsync("(document.getElementById('name').value = 'abc', document.getElementById('name').focus(), "
            + "document.getElementById('name').setSelectionRange(1, 1), document.getElementById('filter').requestSubmit())");
        await WaitForAsync("location.search === '?name=abc' && document.getElementById('got').textContent === '?name=abc'");
        await WaitForAsync("document.activeElement.id === 'name' && document.activeElement.selectionStart === 1");

        // A recent sign-in that has expired: an action goes to the login page with the way back.
        Assert.Equal("Succeeded", await SignInAsync());
        clock.Advance(TimeSpan.FromMinutes(6));
        await OpenAsync();
        await EvaluateAsync("document.getElementById('delete').click()");
        await WaitForAsync("document.title === 'login 1 /search'");

        // So does an upload, which does not go through the same code.
        await OpenAsync();
        await EvaluateAsync("(() => { const files = new DataTransfer(); files.items.add(new File(['x'], 'a.txt')); "
            + "document.getElementById('file').files = files.files; document.querySelector('#upload button').click(); })()");
        await WaitForAsync("document.title === 'login 1 /search'");

        async Task<string> SignInAsync() => (await chrome.EvaluateAsync(session,
            "WebLogic.http.post('/auth/login', { login: 'alice', password: '" + AuthTestSite.Password + "' }).then((r) => r.data.status)")).GetString() ?? "";
    }
}

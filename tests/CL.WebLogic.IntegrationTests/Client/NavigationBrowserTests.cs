using CL.WebLogic.Results;
using CL.WebLogic.Routing.Models;
using CL.WebLogic.Routing.Services;
using CL.WebLogic.Testing.Services;

namespace CL.WebLogic.IntegrationTests.Client;

/// <summary>
/// Partial navigation in a real browser under the default CSP (nonces and Trusted Types enforced).
/// Regression: updating <c>wl-config</c> assigned a script's text, so every navigation fell back to a full load.
/// </summary>
public sealed class NavigationBrowserTests
{
    private const string Layout = """
        <!doctype html><html><head><title>{model:name}</title>
        <script src="{asset:app.js}"></script>
        {weblogic_scripts}</head><body><main data-wl-shell data-wl-layout="test">{renderbody}</main></body></html>
        """;

    private const string App = """
        window.violations = [];
        window.mounts = [];
        document.addEventListener('securitypolicyviolation', (e) => window.violations.push(e.violatedDirective + ' ' + e.sample));
        document.addEventListener('wl:ready', (e) => e.detail.modules.define('probe', (element) => {
          window.mounts.push('+' + element.id);
          return () => window.mounts.push('-' + element.id);
        }));
        document.addEventListener('click', (e) => { if (e.target.id === 'kept') e.preventDefault(); });
        """;

    private static readonly (string Name, string Body)[] Pages =
    [
        ("one", """<h1>one</h1><div id="one" data-wl-module="probe"></div><a id="kept" href="/two">kept</a><a id="next" href="/two">two</a><a id="extra" href="/three">three</a>"""),
        ("two", """<h1>two</h1><style>#styled{width:123px}</style><div id="styled" data-wl-module="probe"></div><script type="application/json" id="data">{"a":1}</script>"""),
        ("three", """<h1>three</h1><script src="{asset:extra.js}"></script>""")
    ];

    [Fact]
    public async Task Swaps_under_trusted_types_remounts_modules_and_loads_pages_with_new_scripts_in_full()
    {
        var browser = ClientRuntimeTests.FindBrowser();
        if (browser is null)
            return; // no Chrome/Edge on this machine; CI provides one

        await using var host = await WebLogicTestHost.StartAsync(new WebLogicTestHostOptions
        {
            EnvironmentName = "Development",
            ConfigureWebLogic = w => w.AddContributor(new DelegateContributor(b =>
            {
                foreach (var (name, _) in Pages)
                    b.MapPage("/" + name, (_, _) => ValueTask.FromResult<WebResult>(WebResult.Page("templates/" + name, new { name }))).AllowAnonymous();
            }), new WebContributorDescriptor { Id = "tests.navigation", Name = "Navigation" })
        });
        host.WriteContentFile("theme/layouts/test.html", Layout);
        host.WriteContentFile("theme/assets/app.js", App);
        host.WriteContentFile("theme/assets/extra.js", "window.extraRan = true;");
        foreach (var (name, body) in Pages)
            host.WriteContentFile($"theme/templates/{name}.html", "{layout:layouts/test}" + body);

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
            Assert.Fail($"Never true: {expression}. Title '{await EvaluateAsync("document.title")}', violations: {await EvaluateAsync("window.violations")}");
        }

        await chrome.SendAsync("Page.navigate", new { url = new Uri(host.BaseAddress, "/one").ToString() }, session);
        await WaitForAsync("!!window.mounts && window.mounts.length === 1");

        // A handler on the document wins over partial navigation.
        await EvaluateAsync("(window.marker = 'same document', document.getElementById('kept').click())");
        await Task.Delay(500);
        Assert.Equal("one", await EvaluateAsync("document.title"));

        await EvaluateAsync("document.getElementById('next').click()");
        await WaitForAsync("document.title === 'two'");
        Assert.Equal("same document", await EvaluateAsync("window.marker"));
        Assert.Equal("+one,-one,+styled", await EvaluateAsync("window.mounts"));
        Assert.Equal("{\"a\":1}", await EvaluateAsync("document.getElementById('data').textContent"));
        Assert.Equal("123px", await EvaluateAsync("getComputedStyle(document.getElementById('styled')).width"));
        Assert.True("" == await EvaluateAsync("window.violations"), await EvaluateAsync("window.violations"));

        await EvaluateAsync("history.back()");
        await WaitForAsync("document.title === 'one'");
        Assert.Equal("same document", await EvaluateAsync("window.marker"));

        // Audit: a question stayed open over the next page, and its OK ran the old page's action there.
        await EvaluateAsync("(window.answer = 'open', WebLogic.ui.confirm('Leave?').then((yes) => { window.answer = yes; }))");
        await WaitForAsync("!!document.querySelector('dialog:modal')");
        await EvaluateAsync("history.forward()");
        await WaitForAsync("document.title === 'two' && window.answer === false");
        Assert.Equal("null", await EvaluateAsync("document.querySelector('dialog')"));
        Assert.Equal("same document", await EvaluateAsync("window.marker"));
        await EvaluateAsync("history.back()");
        await WaitForAsync("document.title === 'one'");

        // Page three needs a script this document has not loaded: a normal load runs it.
        await EvaluateAsync("document.getElementById('extra').click()");
        await WaitForAsync("window.extraRan === true");
        Assert.Equal("undefined", await EvaluateAsync("window.marker"));
    }
}

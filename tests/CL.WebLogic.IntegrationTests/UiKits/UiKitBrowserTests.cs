using CL.WebLogic.IntegrationTests.Client;
using CL.WebLogic.UiKits.Services;
using Microsoft.Extensions.DependencyInjection;

namespace CL.WebLogic.IntegrationTests.UiKits;

/// <summary>
/// Every kit in a real browser under the default CSP (nonces and Trusted Types enforced): forms, errors, toast, overlay,
/// dialog, wizard and controls that save at once, without a console error or a CSP violation.
/// Set <c>WEBLOGIC_SCREENSHOTS</c> to a folder to keep pictures of the pages.
/// </summary>
public sealed class UiKitBrowserTests
{
    [Theory]
    [InlineData("plain")]
    [InlineData("bootstrap5")]
    [InlineData("bootstrap6")]
    public Task Works_without_console_or_csp_errors(string kit) => WalkThroughAsync(kit);

    /// <summary>
    /// The other sample kits, with the stylesheets in <c>samples/ui-kits/vendor</c>. <c>WEBLOGIC_KIT</c> picks one.
    /// </summary>
    [Fact]
    public async Task Every_other_sample_kit_works_too()
    {
        var only = Environment.GetEnvironmentVariable("WEBLOGIC_KIT");
        var failures = new System.Collections.Concurrent.ConcurrentBag<string>();
        var kits = UiKitTestSite.SampleKits.Where(k => string.IsNullOrEmpty(only) ? k is not ("bootstrap5" or "bootstrap6") : k == only).ToList();
        await Parallel.ForEachAsync(kits, new ParallelOptions { MaxDegreeOfParallelism = 4 }, async (kit, _) =>
        {
            try
            {
                await WalkThroughAsync(kit);
            }
            catch (Exception ex)
            {
                failures.Add($"{kit}: {ex.Message}");
            }
        });
        Assert.True(failures.IsEmpty, string.Join("\n\n", failures.Order(StringComparer.Ordinal)));
    }

    private static async Task WalkThroughAsync(string kit)
    {
        var browser = ClientRuntimeTests.FindBrowser();
        if (browser is null)
            return; // no Chrome/Edge on this machine; CI provides one

        await using var host = await UiKitTestSite.StartAsync(kit);
        await using var chrome = await ChromeDevTools.LaunchAsync(browser);
        var target = await chrome.SendAsync("Target.createTarget", new { url = "about:blank" });
        var session = (await chrome.SendAsync("Target.attachToTarget", new { targetId = target.GetProperty("targetId").GetString(), flatten = true })).GetProperty("sessionId").GetString()!;
        foreach (var domain in new[] { "Runtime.enable", "Log.enable", "Page.enable" })
            await chrome.SendAsync(domain, null, session);
        await chrome.SendAsync("Emulation.setDeviceMetricsOverride", new { width = 900, height = 900, deviceScaleFactor = 1, mobile = false }, session);

        async Task<string> Js(string expression) => (await chrome.EvaluateAsync(session, "String(" + expression + ")")).GetString() ?? "(threw)";
        async Task Until(string expression)
        {
            for (var i = 0; i < 150; i++)
            {
                if (await Js(expression) == "true")
                    return;
                await Task.Delay(50);
            }
            Assert.Fail($"[{kit}] never true: {expression}\n{string.Join('\n', chrome.Complaints)}");
        }
        async Task Open(string path)
        {
            await chrome.SendAsync("Page.navigate", new { url = new Uri(host.BaseAddress, path).ToString() }, session);
            await Until($"location.pathname === '{path}' && document.readyState === 'complete' && !!window.WebLogic");
        }
        async Task Shot(string name)
        {
            if (Environment.GetEnvironmentVariable("WEBLOGIC_SCREENSHOTS") is not { Length: > 0 } folder)
                return;
            await Task.Delay(400); // transitions
            var image = await chrome.SendAsync("Page.captureScreenshot", new { captureBeyondViewport = name.StartsWith("form", StringComparison.Ordinal) }, session);
            Directory.CreateDirectory(folder);
            await File.WriteAllBytesAsync(Path.Combine(folder, $"{kit}-{name}.png"), image.GetProperty("data").GetBytesFromBase64());
        }

        // Forms: what the server renders, then errors the browser and the server find.
        await Open("/form");
        Assert.Equal(kit, await Js("WebLogic.ui.kit"));
        await Until("[...document.styleSheets].every((s) => { try { return s.cssRules.length > 0; } catch { return false; } })");
        Assert.Equal("none", await Js("getComputedStyle(document.querySelector('[data-wl-field=OnlyForAlpha]')).display")); // hidden by its condition
        await Shot("form");
        await Js("document.querySelector('form[data-wl-form=all-types] button[type=submit]').click()");
        await Until("document.querySelectorAll('[data-wl-error]').length > 3");
        Assert.Equal("true", await Js("document.querySelector('[name=Text]').getAttribute('aria-invalid')"));
        var invalid = host.Services.GetRequiredService<WebUiKitRegistry>().Current.InvalidClass;
        if (invalid.Length > 0)
            Assert.Equal("true", await Js($"document.querySelector('[name=Text]').matches('.{invalid.Replace(" ", ".")}')"));
        // Every message is visible, and in the same place whether the browser or the server wrote it.
        Assert.Equal("", await Js("[...document.querySelectorAll('[data-wl-error]')].filter((e) => e.offsetHeight === 0).map((e) => e.outerHTML).join()"));
        await Shot("form-errors");

        // Toast, overlay and dialog.
        Assert.Equal("true", await Js("WebLogic.ui.toast('Saved it', 'success', { duration: 0 }).isConnected"));
        if (kit.StartsWith("bootstrap", StringComparison.Ordinal))
            Assert.Equal("alert", await Js("document.querySelector('[data-wl-toasts] > *').getAttribute('role')")); // as the framework documents
        await Until($"getComputedStyle(document.querySelector('[data-wl-toasts] > *')).opacity === '1' && document.querySelector('[data-wl-toasts] > *').offsetHeight > 15");
        await Shot("toast");
        await Js("document.querySelector('[data-wl-toasts] button').click()");
        await Until("document.querySelectorAll('[data-wl-toasts] > *').length === 0");
        Assert.Equal("true", await Js("(window.overlay = WebLogic.ui.overlay('Done', 'All good', 'success', 0)).offsetHeight > 0"));
        await Shot("overlay");
        await Js("window.overlay.click()");
        await Until("!window.overlay.isConnected");

        // Wizard steps, swapped in by the client.
        await Open("/steps");
        await Js("document.querySelector('[name=First]').value = 'x'");
        await Js("document.querySelector('button[type=submit]').click()");
        await Until("!!document.querySelector('[name=Second]')");
        await Shot("wizard");

        // Controls that save at once, and an action that asks first.
        await Open("/save");
        await Js("document.getElementById('lamp').click()");
        await Until("document.getElementById('lamp').dataset.wlSaveState === 'saved'");
        Assert.Equal("Saved", await Js("document.querySelector('[data-wl-save-status]').textContent"));
        await Js("document.getElementById('bad').click()");
        await Until("document.getElementById('bad').dataset.wlSaveState === 'failed'");
        Assert.Equal("false", await Js("document.getElementById('bad').checked"));
        await Until("document.querySelector('[data-wl-toasts]').textContent.includes('The lamp is broken.')");
        // A real key press on the slider: trusted events, so the browser's own input and change.
        await Js("document.getElementById('level').focus()");
        foreach (var type in new[] { "keyDown", "keyUp" })
            await chrome.SendAsync("Input.dispatchKeyEvent", new { type, key = "ArrowRight", code = "ArrowRight", windowsVirtualKeyCode = 39 }, session);
        await Until("document.getElementById('level').dataset.wlSaveState === 'saved' && document.getElementById('level').value === '3'");
        await Js("document.getElementById('remove').click()");
        await Until("!!document.querySelector('dialog:modal')");
        await Until("document.querySelector('dialog').offsetHeight > 40 && getComputedStyle(document.querySelector('dialog')).opacity === '1' && getComputedStyle(document.querySelector('dialog')).visibility === 'visible'");
        await Shot("dialog");
        await Js("[...document.querySelectorAll('dialog button')].at(-1).click()");
        await Until("document.querySelector('[data-wl-toasts]').textContent.includes('Removed.')");
        Assert.Equal("null", await Js("document.querySelector('dialog')"));

        await Js("console.log('flush')");
        // Some stylesheets ask for web fonts that are not in this repository (or, under the CSP, from elsewhere). The text falls back.
        var complaints = chrome.Complaints.Where(c => !(c.Contains("font-src", StringComparison.Ordinal) || c.Contains(".woff", StringComparison.Ordinal) || c.Contains(".ttf", StringComparison.Ordinal))).ToList();
        Assert.True(complaints.Count == 0, string.Join('\n', complaints));
    }

    [Fact]
    public async Task A_page_script_that_still_calls_setAdapter_is_named_and_stops_nothing_else()
    {
        var browser = ClientRuntimeTests.FindBrowser();
        if (browser is null)
            return; // no Chrome/Edge on this machine; CI provides one

        await using var host = await UiKitTestSite.StartAsync();
        host.WriteContentFile("theme/assets/old.js", """
            (window.WebLogicPending = window.WebLogicPending || []).push((wl) => wl.ui.setAdapter({ toast() {} }), () => { window.secondRan = true; });
            document.addEventListener('wl:ready', () => { window.ready = true; });
            """);
        host.WriteContentFile("theme/templates/steps.html", "<!doctype html><html><head><title>t</title><script src=\"{asset:old.js}\"></script>{weblogic_scripts}</head><body>{form:three-steps}</body></html>");
        await using var chrome = await ChromeDevTools.LaunchAsync(browser);
        var target = await chrome.SendAsync("Target.createTarget", new { url = "about:blank" });
        var session = (await chrome.SendAsync("Target.attachToTarget", new { targetId = target.GetProperty("targetId").GetString(), flatten = true })).GetProperty("sessionId").GetString()!;
        await chrome.SendAsync("Runtime.enable", null, session);
        await chrome.SendAsync("Page.navigate", new { url = new Uri(host.BaseAddress, "/steps").ToString() }, session);

        var state = "";
        for (var i = 0; i < 100 && state != "true true"; i++)
        {
            await Task.Delay(50);
            state = (await chrome.EvaluateAsync(session, "`${window.secondRan} ${window.ready}`")).GetString() ?? "";
        }
        Assert.Equal("true true", state);
        Assert.Contains(chrome.Complaints, c => c.Contains("ui.setAdapter was removed in 5.2", StringComparison.Ordinal));
    }
}

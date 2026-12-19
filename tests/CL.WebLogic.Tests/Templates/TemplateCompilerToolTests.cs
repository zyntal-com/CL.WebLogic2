using System.Diagnostics;
using CL.WebLogic.Testing.Services;

namespace CL.WebLogic.Tests.Templates;

public sealed class TemplateCompilerToolTests
{
    [Fact]
    public async Task GeneratesDeterministicallyAndRemovesDeletedTemplates()
    {
        using var context = new FakeWebLogicContext();
        var theme = Path.Combine(context.DataDirectory, "theme");
        var templates = Path.Combine(theme, "templates");
        var assets = Path.Combine(theme, "assets");
        var hidden = Path.Combine(theme, ".hidden");
        Directory.CreateDirectory(templates);
        Directory.CreateDirectory(assets);
        Directory.CreateDirectory(hidden);
        await File.WriteAllTextAsync(Path.Combine(templates, "one.html"), "<p>{model:title}</p>");
        await File.WriteAllTextAsync(Path.Combine(templates, "two.html"), "two");
        await File.WriteAllTextAsync(Path.Combine(assets, "unsafe.html"), "<button onclick=\"evil()\">x</button>");
        await File.WriteAllTextAsync(Path.Combine(hidden, "unsafe.html"), "<button onclick=\"evil()\">x</button>");
        var output = Path.Combine(context.DataDirectory, "generated.cs");

        Assert.Equal(0, (await RunAsync(theme, output, "test-theme")).ExitCode);
        var first = await File.ReadAllTextAsync(output);
        Assert.Contains("ThemeId => \"test-theme\"", first, StringComparison.Ordinal);
        Assert.Contains("templates/one.html", first, StringComparison.Ordinal);
        Assert.Contains("templates/two.html", first, StringComparison.Ordinal);
        Assert.DoesNotContain("unsafe.html", first, StringComparison.Ordinal);
        Assert.Equal(0, (await RunAsync(theme, output, "test-theme")).ExitCode);
        Assert.Equal(first, await File.ReadAllTextAsync(output));
        File.Delete(Path.Combine(templates, "two.html"));
        Assert.Equal(0, (await RunAsync(theme, output)).ExitCode);
        Assert.DoesNotContain("templates/two.html", await File.ReadAllTextAsync(output), StringComparison.Ordinal);
    }

    [Fact]
    public async Task InvalidTemplateFailsWithPathAndDoesNotReplaceOutput()
    {
        using var context = new FakeWebLogicContext();
        var theme = Path.Combine(context.DataDirectory, "theme");
        Directory.CreateDirectory(Path.Combine(theme, "templates"));
        await File.WriteAllTextAsync(Path.Combine(theme, "templates", "bad.html"), "<button onclick=\"{model:x}\">x</button>");
        var output = Path.Combine(context.DataDirectory, "generated.cs");
        await File.WriteAllTextAsync(output, "previous");
        var result = await RunAsync(theme, output);
        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("templates/bad.html", result.Error, StringComparison.Ordinal);
        Assert.Equal("previous", await File.ReadAllTextAsync(output));
    }

    private static async Task<(int ExitCode, string Error)> RunAsync(string theme, string output, string? themeId = null)
    {
        var configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !Directory.Exists(Path.Combine(root.FullName, "tools", "CL.WebLogic.TemplateCompiler")))
            root = root.Parent;
        Assert.NotNull(root);
        var tool = Path.Combine(root.FullName, "tools", "CL.WebLogic.TemplateCompiler", "bin", configuration, "net11.0", "CL.WebLogic.TemplateCompiler.dll");
        var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
        start.ArgumentList.Add(tool);
        start.ArgumentList.Add(theme);
        start.ArgumentList.Add(output);
        if (themeId is not null)
            start.ArgumentList.Add(themeId);
        using var process = Process.Start(start)!;
        var error = process.StandardError.ReadToEndAsync();
        var standardOutput = process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        await standardOutput;
        return (process.ExitCode, await error);
    }
}

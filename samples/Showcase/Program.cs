using CL.WebLogic;
using CL.WebLogic.Hosting.Services;
using Microsoft.AspNetCore.DataProtection;
using Samples.Hosting;
using Showcase.Application;

// Container health check: `dotnet Showcase.dll --probe`.
if (HealthProbe.IsProbe(args))
    return await HealthProbe.RunAsync(args);

// ── 1. Environment → CodeLogic config files ─────────────────────────────────
var paths = SamplePaths.FromEnvironment();
ShowcaseSetup.WriteConfig(paths);

// ── 2. Boot CodeLogic before the web host ───────────────────────────────────
var init = await CodeLogic.CodeLogic.InitializeAsync(o =>
{
    o.FrameworkRootPath = paths.FrameworkRoot;
    o.ApplicationRootPath = paths.ApplicationRoot;
    o.AppVersion = "5.0.0";
    o.HandleShutdownSignals = false; // ASP.NET Core owns Ctrl+C / SIGTERM
});
if (!init.Success || init.ShouldExit)
{
    await Console.Error.WriteLineAsync($"CodeLogic init failed: {init.Message}");
    return 1;
}

await WebLogicBootstrap.LoadAsync();
await CodeLogic.CodeLogic.ConfigureAsync();
await CodeLogic.CodeLogic.StartAsync();

// ── 3. The web host ──────────────────────────────────────────────────────────
var builder = WebApplication.CreateBuilder(args);
builder.Services.AddDataProtection()
    .SetApplicationName("Showcase")
    .PersistKeysToFileSystem(new DirectoryInfo(paths.KeysFolder));
builder.AddCodeLogicWebLogic(web => ShowcaseSetup.ConfigureWebLogic(web, paths, builder.Environment.IsDevelopment()));

var app = builder.Build();
app.UseCodeLogicWebLogic();
app.MapCodeLogicWebLogic();
await app.RunAsync();
return 0;

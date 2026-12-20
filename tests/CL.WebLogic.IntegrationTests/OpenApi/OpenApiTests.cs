using System.Net;
using System.Text.Json;
using CL.WebLogic.Hosting.Services;
using CL.WebLogic.IntegrationTests.Security;
using CL.WebLogic.Results;
using CL.WebLogic.Routing.Models;
using CL.WebLogic.Routing.Services;
using CL.WebLogic.Testing.Services;
using Microsoft.Extensions.DependencyInjection;

namespace CL.WebLogic.IntegrationTests.OpenApi;

public sealed class OpenApiTests
{
    public sealed record CreateOrder(int ProductId, int Quantity, string? Note);

    public sealed record Order(Guid Id, int ProductId, int Quantity, DateTimeOffset Created, Order? Replaces, IReadOnlyList<OrderLine> Lines);

    public sealed record OrderLine(string Sku, decimal Price);

    private static readonly DateTimeOffset Since = new(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Sunset = new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static Task<WebLogicTestHost> StartAsync(string environment = "Development") =>
        SecurityTestSite.StartAsync(config => config.PublicBaseUrl = "https://shop.test", builder =>
        {
            builder.AddContributor(new DelegateContributor(b =>
            {
                var v1 = b.MapApiVersion("v1").WithTags("orders").Deprecated(Since, Sunset, "https://shop.test/docs/v2");
                v1.MapApi("/orders/{id:guid}", (_, _) => ValueTask.FromResult<WebResult>(WebResult.Json(new { ok = 1 })))
                    .AllowAnonymous().WithName("orders.get.v1").WithDescription("Gets an order").Produces<Order>().ProducesProblem(404);

                var v2 = b.MapApiVersion("v2").WithTags("orders");
                v2.MapApi("/orders", (_, _) => ValueTask.FromResult<WebResult>(WebResult.Json(new { ok = 2 })), "POST")
                    .RequirePermissions("orders.write").WithName("orders.create").Accepts<CreateOrder>().Produces<Order>(201)
                    .WithQueryParameter("dryRun", typeof(bool), description: "Validate only");
                v2.MapApi("/orders/{*path}", (_, _) => ValueTask.FromResult<WebResult>(WebResult.Json(new { ok = 3 })))
                    .AllowAnonymous().ExcludeFromOpenApi();
                b.MapPage("/page", (_, _) => ValueTask.FromResult<WebResult>(WebResult.Html("<p>page</p>"))).AllowAnonymous();
            }), new WebContributorDescriptor { Id = "tests.openapi", Name = "OpenAPI" });
        }, new WebLogicTestHostOptions { EnvironmentName = environment });

    [Fact]
    public async Task The_document_describes_api_routes_schemas_parameters_and_security()
    {
        await using var host = await StartAsync();

        var response = await host.Client.GetAsync("/_weblogic/openapi.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var doc = JsonElement.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal("3.1.1", doc.GetProperty("openapi").GetString());
        Assert.Equal("https://shop.test", doc.GetProperty("servers")[0].GetProperty("url").GetString());
        var paths = doc.GetProperty("paths");
        Assert.False(paths.TryGetProperty("/page", out _));
        Assert.DoesNotContain(paths.EnumerateObject(), p => p.Name.StartsWith("/_weblogic", StringComparison.Ordinal) || p.Name.Contains("{path}", StringComparison.Ordinal));

        var get = paths.GetProperty("/api/v1/orders/{id}").GetProperty("get");
        Assert.Equal("orders.get.v1", get.GetProperty("operationId").GetString());
        Assert.True(get.GetProperty("deprecated").GetBoolean());
        var id = get.GetProperty("parameters")[0];
        Assert.Equal("path", id.GetProperty("in").GetString());
        Assert.Equal("uuid", id.GetProperty("schema").GetProperty("format").GetString());
        Assert.Equal("#/components/schemas/Order", get.GetProperty("responses").GetProperty("200").GetProperty("content").GetProperty("application/json").GetProperty("schema").GetProperty("$ref").GetString());
        Assert.True(get.GetProperty("responses").GetProperty("404").GetProperty("content").TryGetProperty("application/problem+json", out _));
        Assert.Empty(get.GetProperty("security")[0].EnumerateObject()); // anonymous: credentials optional

        var post = paths.GetProperty("/api/v2/orders").GetProperty("post");
        Assert.Equal("#/components/schemas/CreateOrder", post.GetProperty("requestBody").GetProperty("content").GetProperty("application/json").GetProperty("schema").GetProperty("$ref").GetString());
        Assert.True(post.GetProperty("responses").TryGetProperty("201", out _));
        Assert.True(post.GetProperty("responses").TryGetProperty("400", out _));
        Assert.True(post.GetProperty("responses").TryGetProperty("401", out _));
        Assert.Contains("orders.write", post.GetProperty("description").GetString());
        Assert.Equal("boolean", post.GetProperty("parameters")[0].GetProperty("schema").GetProperty("type").GetString());
        Assert.Contains(post.GetProperty("security").EnumerateArray(), s => s.TryGetProperty("session", out _));

        var schemas = doc.GetProperty("components").GetProperty("schemas");
        var order = schemas.GetProperty("Order").GetProperty("properties");
        Assert.Equal("date-time", order.GetProperty("created").GetProperty("format").GetString());
        // The recursive reference points into the component, not at the document root.
        Assert.StartsWith("#/components/schemas/Order", order.GetProperty("replaces").ToString().Split("\"$ref\":\"")[1], StringComparison.Ordinal);
        Assert.Equal("cookie", doc.GetProperty("components").GetProperty("securitySchemes").GetProperty("session").GetProperty("in").GetString());
    }

    [Fact]
    public async Task Each_version_has_its_own_document()
    {
        await using var host = await StartAsync();

        var v1 = JsonElement.Parse(await host.Client.GetStringAsync("/_weblogic/openapi/v1.json"));
        Assert.Equal("v1", v1.GetProperty("info").GetProperty("version").GetString());
        Assert.Equal(["/api/v1/orders/{id}"], v1.GetProperty("paths").EnumerateObject().Select(p => p.Name));
        Assert.Equal(HttpStatusCode.NotFound, (await host.Client.GetAsync("/_weblogic/openapi/v9.json")).StatusCode);
        // Security audit LOW-11: every unknown version used to add a cache entry for good.
        var builder = host.Services.GetRequiredService<CL.WebLogic.OpenApi.Services.WebOpenApiDocumentBuilder>();
        var cached = builder.CachedDocuments;
        for (var i = 0; i < 20; i++)
            await host.Client.GetAsync($"/_weblogic/openapi/x{i}.json");
        Assert.Equal(cached, builder.CachedDocuments);
    }

    [Fact]
    public async Task Deprecated_routes_send_deprecation_sunset_and_link_headers()
    {
        await using var host = await StartAsync();

        var deprecated = await host.Client.GetAsync("/api/v1/orders/" + Guid.NewGuid());
        Assert.Equal(HttpStatusCode.OK, deprecated.StatusCode);
        Assert.Equal("@" + Since.ToUnixTimeSeconds(), deprecated.Headers.GetValues("Deprecation").Single());
        Assert.Equal("Fri, 01 Jan 2027 00:00:00 GMT", deprecated.Headers.GetValues("Sunset").Single());
        Assert.Contains("<https://shop.test/docs/v2>; rel=\"deprecation\"", deprecated.Headers.GetValues("Link").Single());

        var current = await host.Client.GetAsync("/api/v2/orders/anything");
        Assert.False(current.Headers.Contains("Deprecation"));
    }

    [Fact]
    public async Task Production_hides_the_document_like_the_explorer()
    {
        await using var host = await StartAsync("Production");
        var response = await host.Client.GetAsync("/_weblogic/openapi.json");
        Assert.DoesNotContain("\"openapi\"", await response.Content.ReadAsStringAsync()); // the test site's fallback answers instead
    }

    [Fact]
    public void Bad_versions_and_deprecations_are_refused()
    {
        var mapper = new WebContributionBuilder(new WebContributorDescriptor { Id = "x", Name = "x" }, Microsoft.Extensions.DependencyInjection.ServiceCollectionContainerBuilderExtensions.BuildServiceProvider(new Microsoft.Extensions.DependencyInjection.ServiceCollection()));
        Assert.Throws<ArgumentException>(() => mapper.MapApiVersion("v1/../admin"));
        Assert.Throws<ArgumentException>(() => mapper.MapApi("/a", (_, _) => default).Deprecated(Since, Since.AddDays(-1)));
        Assert.Throws<ArgumentException>(() => mapper.MapApi("/b", (_, _) => default).Deprecated(Since, link: "javascript:alert(1)"));
    }
}

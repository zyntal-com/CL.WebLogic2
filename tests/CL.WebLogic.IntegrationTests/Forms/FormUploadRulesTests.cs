using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CL.WebLogic.Forms.Models;
using CL.WebLogic.Forms.Uploads;
using CL.WebLogic.Hosting.Services;
using CL.WebLogic.Runtime.Models;

namespace CL.WebLogic.IntegrationTests.Forms;

public sealed class FormUploadRulesTests
{
    // Stands in for a per-tenant limit: a query string picks it.
    private sealed class Limits : IWebUploadRules
    {
        public ValueTask<WebFileRules> ResolveAsync(WebRequestContext request, string formId, WebFieldDefinition field, WebFileRules declared, CancellationToken cancellationToken) =>
            ValueTask.FromResult(request.GetQuery("limit") switch
            {
                "file" => declared with { MaxBytes = 40 },
                "total" => declared with { MaxTotalBytes = 40 },
                _ => declared
            });
    }

    private static async Task<(HttpStatusCode Status, JsonElement Json)> PostAsync(string query)
    {
        await using var host = await FormsTestSite.StartAsync(builder: web => web.UseUploadRules<Limits>());
        var page = await host.Client.GetStringAsync("/avatar");
        var multipart = new MultipartFormDataContent();
        foreach (var (key, value) in FormsTestSite.HiddenFields(page))
            multipart.Add(new StringContent(value), key);
        var png = new byte[64];
        ((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]).CopyTo(png);
        BinaryPrimitives.WriteInt32BigEndian(png.AsSpan(8), 13);
        "IHDR"u8.CopyTo(png.AsSpan(12));
        BinaryPrimitives.WriteInt32BigEndian(png.AsSpan(16), 4);
        BinaryPrimitives.WriteInt32BigEndian(png.AsSpan(20), 4);
        var file = new ByteArrayContent(png);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        multipart.Add(file, "Avatar", "me.png");
        var response = await host.Client.SendAsync(FormsTestSite.AsClient(new HttpRequestMessage(HttpMethod.Post, "/avatar" + query) { Content = multipart }));
        return (response.StatusCode, await response.Content.ReadFromJsonAsync<JsonElement>());
    }

    [Fact]
    public async Task Without_a_request_limit_the_declared_rules_apply() => Assert.Equal(HttpStatusCode.OK, (await PostAsync("")).Status);

    [Theory]
    [InlineData("?limit=file", "Avatar: me.png is larger than 0 KB.")]
    [InlineData("?limit=total", "Avatar: the files together are larger than 0 KB.")]
    public async Task A_request_limit_refuses_the_upload(string query, string message)
    {
        var (status, json) = await PostAsync(query);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
        Assert.Equal(message, json.GetProperty("errors").GetProperty("Avatar")[0].GetString());
    }
}

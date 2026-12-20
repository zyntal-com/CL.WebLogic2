using System.ComponentModel.DataAnnotations;
using CL.WebLogic.Forms.Attributes;
using CL.WebLogic.Forms.Models;
using CL.WebLogic.Forms.Rendering;
using CL.WebLogic.Forms.Services;
using CL.WebLogic.Results;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;

namespace CL.WebLogic.Tests.Forms;

/// <summary>Regression tests for the forms audit: repeater indexes, canonical choices, form action, redirects, mapping.</summary>
public sealed class FormHardeningTests
{
    public sealed class ShipmentLine
    {
        public bool Fragile { get; set; }

        [WebShowWhen(nameof(Fragile), "true"), Required]
        public string? Packing { get; set; }

        [Range(1, 99)]
        public int Quantity { get; set; } = 1;
    }

    public sealed class ShipmentForm
    {
        [WebOptions("dk|Denmark", "se|Sweden")]
        public string? Country { get; set; }

        [WebRepeater(Min = 0, Max = 5)]
        public List<ShipmentLine> Lines { get; set; } = [];
    }

    public sealed class ProfileForm
    {
        public bool Business { get; set; }

        [WebShowWhen(nameof(Business), "true")]
        public string? Company { get; set; }

        public string? Name { get; set; }

        public string? Plan { get; set; }
    }

    public sealed class Profile
    {
        public bool Business { get; set; }

        public string? Company { get; set; } = "ACME";

        public string? Name { get; set; }

        public string? Plan { get; set; } = "gold";
    }

    private sealed class PlanIsReadOnly : IWebFormConfigurator<ProfileForm>
    {
        public void Configure(WebFormBuilder<ProfileForm> form) => form.Field(f => f.Plan).Field.ReadOnly = true;
    }

    [Fact]
    public void Repeater_rules_and_show_when_use_the_posted_indexes()
    {
        var (_, errors) = FormTestServices.BindAndValidate<ShipmentForm>(("Lines[3].Fragile", "true"), ("Lines[3].Quantity", "500"));

        Assert.Contains("Packing is required.", errors.For("Lines[3].Packing"));
        Assert.Contains("Quantity must be at most 99.", errors.For("Lines[3].Quantity"));
        Assert.Empty(errors.For("Lines[0].Quantity"));
    }

    [Fact]
    public void Choices_store_the_option_spelling()
    {
        var (shipment, errors) = FormTestServices.BindAndValidate<ShipmentForm>(("Country", "DK"));
        Assert.False(errors.Any);
        Assert.Equal("dk", shipment.Country);

        var (contact, _) = FormTestServices.BindAndValidate<ContactForm>(("Colors", "RED"), ("Colors", "red"), ("Colors", "Blue"));
        Assert.Equal(["red", "blue"], contact.Colors);
    }

    [Theory]
    [InlineData("/\\evil.example/x", "action=\"/%5Cevil.example/x\"")]
    [InlineData("/café", "action=\"/caf%C3%A9\"")]
    public async Task Default_action_is_the_escaped_path(string path, string expected)
    {
        var html = await RenderAsync(path);
        Assert.Contains(expected, html);
    }

    [Fact]
    public async Task Default_action_is_left_out_when_the_path_is_not_plainly_local()
    {
        var html = await RenderAsync("//evil.example/x");
        Assert.DoesNotContain("action=", html);
    }

    private static Task<string> RenderAsync(string path)
    {
        var http = new DefaultHttpContext();
        http.Request.Path = new PathString(path);
        return new PlainFormRenderer(FormTestServices.RendererServices()).RenderAsync(new WebFormRenderRequest
        {
            Definition = WebFormDefinitionBuilder.Build(typeof(ContactForm)),
            HttpContext = http
        }, CancellationToken.None).AsTask();
    }

    [Theory]
    [InlineData("/a/b?x=1", "/a/b?x=1")]
    [InlineData("/\\evil.example/x", "/%5Cevil.example/x")]
    [InlineData("//evil.example/x", "/evil.example/x")]
    [InlineData("/café ok", "/caf%C3%A9%20ok")]
    [InlineData("/a\r\nSet-Cookie: x", "/a%0D%0ASet-Cookie:%20x")]
    public void Local_redirects_are_header_safe_and_same_origin(string location, string expected) =>
        Assert.Equal(expected, RedirectResult.SafeLocal(location));

    [Theory]
    [InlineData("Lines[3].Country", "Lines.Country")]
    [InlineData("Lines[__index__].Country", "Lines.Country")]
    [InlineData("Country", "Country")]
    public void Options_keys_drop_item_indexes(string key, string expected) =>
        Assert.Equal(expected, WebFormRenderRequest.OptionsKey(key));

    [Fact]
    public void Mapping_a_submission_skips_hidden_and_read_only_fields()
    {
        var services = new ServiceCollection().AddSingleton<IWebFormConfigurator<ProfileForm>, PlanIsReadOnly>().BuildServiceProvider();
        var definitions = new WebFormDefinitionProvider(services);
        var mapper = new WebFormMapper(definitions);
        var values = FormTestServices.Values(("Business", "false"), ("Name", "Ada"), ("Plan", "free"));
        var definition = definitions.Get<ProfileForm>();
        var model = (ProfileForm)FormTestServices.Binder.Bind(definition, definition.Fields, values, WebFormVisibility.For(definition, values), new WebFormErrors());
        var submission = new WebFormSubmission<ProfileForm>(definition, model, new WebFormErrors(), values);

        var entity = mapper.ToEntity(submission, new Profile());

        Assert.Equal("Ada", entity.Name);
        Assert.Equal("ACME", entity.Company); // hidden by show-when: not cleared
        Assert.Equal("gold", entity.Plan);    // read-only by a configurator: not overwritten

        var plain = mapper.ToEntity(new ProfileForm { Plan = "free" }, new Profile());
        Assert.Equal("gold", plain.Plan);     // the DI mapper reads the configured definition too
    }
}

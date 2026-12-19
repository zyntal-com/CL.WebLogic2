using CL.WebLogic.Templates.Ast;
using CL.WebLogic.Templates.Rendering;

namespace CL.WebLogic.Tests.Templates;

public sealed class TemplateSelectorPathTests
{
    [Fact]
    public void PreparsedPathsPreservePathWalkerBehavior()
    {
        var model = new Dictionary<string, object?>
        {
            ["person"] = new { Name = "Ada" },
            ["rows"] = new[] { "first", "second" }
        };
        var context = new TemplateRenderContext { Model = model, TemplatePath = "test", Globals = new Dictionary<string, object?>(), Output = new System.Text.StringBuilder(), Services = null! };

        foreach (var path in new[] { "", " ", ".", "person.. Name ", "rows.1", "missing.value" })
        {
            var selector = new TemplateSelector(TemplateScope.Model, path);
            var expected = TemplatePathWalker.Resolve(model, path) ?? TemplatePathWalker.Resolve(context.Globals, path);
            Assert.Equal(expected, TemplateValueResolver.Resolve(context, selector));
        }
    }
}


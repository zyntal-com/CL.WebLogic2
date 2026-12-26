using CL.WebLogic.Runtime.Models;

namespace Showcase.Pages;

internal static class PageMeta
{
    public static WebPageMeta Title(string title) => new() { Title = title };
}

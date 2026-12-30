using System.ComponentModel.DataAnnotations;
using CL.WebLogic.Ordering.Models;
using CL.WebLogic.Ordering.Services;

namespace CL.WebLogic.Tests.Ordering;

public sealed class DragOrderTests
{
    private static WebDrop Drop(string id, params string[] order)
    {
        var index = Array.IndexOf(order, id);
        return new WebDrop { Id = id, From = "a", To = "a", Index = index, Before = index >= 0 && index + 1 < order.Length ? order[index + 1] : null, Order = order };
    }

    private static string Placed(WebDrop drop, string[] stored, params string[] movable) =>
        string.Join(' ', WebDragOrder.Place(drop, stored, movable).Value!);

    [Fact]
    public void A_move_keeps_what_the_page_did_not_show_in_its_place()
    {
        Assert.Equal("c a hidden b", Placed(Drop("c", "c", "a", "b"), ["a", "hidden", "b", "c"], "c"));
        Assert.Equal("b a hidden c", Placed(Drop("a", "b", "a"), ["a", "b", "hidden", "c"], "a")); // last of what was shown
        Assert.Equal("x a b", Placed(Drop("x", "x", "a"), ["a", "b"], "x")); // from another list
        Assert.Equal("a b x", Placed(Drop("x", "x"), ["a", "b"], "x"));
    }

    [Fact]
    public void What_may_not_be_moved_and_what_is_not_there_get_the_same_answer()
    {
        var refused = new[]
        {
            WebDragOrder.Place(Drop("b", "b", "a"), ["a", "b"], ["a"]),
            WebDragOrder.Place(Drop("z", "z", "a"), ["a"], ["a"]),
            WebDragOrder.Place(Drop("a", "a", "foreign"), ["a", "b"], ["a"])
        };

        Assert.All(refused, result => Assert.Equal(WebDragErrorCodes.Changed, result.Error!.Code));
        Assert.Single(refused.Select(r => r.Error!.Message).Distinct());
    }

    [Fact]
    public void A_drop_on_a_zone_has_no_order()
    {
        var zone = new WebDrop { Id = "a", Index = -1, Order = [] };

        Assert.True(zone.IsZone);
        Assert.Equal(WebDragErrorCodes.Zone, WebDragOrder.Place(zone, ["a"], ["a"]).Error!.Code);
    }

    [Fact]
    public void An_id_written_another_way_is_not_the_same_item()
    {
        var movable = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "a", "b" };

        var result = WebDragOrder.Place(Drop("A", "A", "b"), ["a", "b"], movable);

        Assert.Equal(WebDragErrorCodes.Changed, result.Error!.Code);
    }

    [Fact]
    public void A_body_that_contradicts_itself_is_invalid()
    {
        static bool Valid(WebDrop drop) => Validator.TryValidateObject(drop, new ValidationContext(drop), null, validateAllProperties: true);

        Assert.True(Valid(Drop("a", "a", "b")));
        Assert.False(Valid(Drop("a", "a", "b", "b")));
        Assert.False(Valid(Drop("a", "a", "b") with { Index = 1 }));
        Assert.False(Valid(Drop("a", "a", "b") with { Before = null }));
        Assert.False(Valid(Drop("a", "a") with { Order = null }));
        Assert.False(Valid(Drop("a", "a") with { Id = new string('a', 201) }));
        Assert.False(Valid(Drop("a", ["a", .. Enumerable.Range(0, WebDrop.MaxItems).Select(i => "n" + i)])));
    }
}

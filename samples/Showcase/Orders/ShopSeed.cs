namespace Showcase.Orders;

/// <summary>Made-up orders for a new shop, placed around today.</summary>
public static class ShopSeed
{
    private static readonly (string Product, decimal Price)[] Products =
    [
        ("Oak table", 4200), ("Chair", 640), ("Rope, 50 m", 185), ("Signal lamp", 720), ("Canvas bag", 240),
        ("Tar soap", 45), ("Brass hook", 95), ("Wool blanket", 890), ("Sea chart", 320), ("Bench", 2650)
    ];

    private static readonly string[] Titles = ["Autumn delivery", "New shop window", "Spare parts", "Summer party", "Office refit", "Gift boxes", "Restaurant opening", "Repeat order"];

    /// <summary>The customers to choose from.</summary>
    public static IReadOnlyList<string> Customers { get; } =
        ["Aarhus Cykler", "Birk & Søn", "Café Nord", "Delta Print", "Fjord Outdoor", "Havnens Fisk", "Lund Møbler", "Nordlys Energi", "Skovgaard", "Vestkysten Brød"];

    /// <summary>The same shop every time, apart from the dates.</summary>
    public static ShopState Create(DateTimeOffset now)
    {
        var orders = Enumerable.Range(0, 34).Select(i => Order(i, now)).ToList();
        return new ShopState
        {
            Orders = orders,
            Activity =
            [
                new(now.AddMinutes(-18), "was paid", "success", 1031),
                new(now.AddHours(-2), "is overdue", "danger", 1027),
                new(now.AddHours(-5), "was created", "info", 1034),
                new(now.AddDays(-1), "was packed", "neutral", 1022)
            ]
        };
    }

    private static Order Order(int i, DateTimeOffset now)
    {
        var created = now.AddDays(-(34 - i)).AddHours(-(i * 5 % 9));
        var status = i > 29 ? (i % 2 == 0 ? OrderStatus.Draft : OrderStatus.Open) : i % 9 == 8 ? OrderStatus.Overdue : i % 3 == 1 ? OrderStatus.Open : OrderStatus.Paid;
        return new Order
        {
            Number = 1001 + i,
            Title = Titles[i * 3 % Titles.Length],
            Customer = Customers[i * 7 % Customers.Count],
            Status = status,
            Labels = i % 4 == 0 ? ["express"] : i % 5 == 0 ? ["gift", "fragile"] : [],
            DeliverOn = DateOnly.FromDateTime(created.DateTime.AddDays(status == OrderStatus.Paid ? 5 : 40)),
            Shipping = i % 3 == 0 ? "van" : "post",
            Discount = i % 6 == 0 ? 10 : 0,
            Lines = [.. Enumerable.Range(0, 1 + i % 3).Select(n => Products[(i + n * 3) % Products.Length]).Select((p, n) => new OrderLine(p.Product, 1 + (i + n) % 6, p.Price))],
            Created = created
        };
    }
}

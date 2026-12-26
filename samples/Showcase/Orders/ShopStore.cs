using Showcase.Application;

namespace Showcase.Orders;

/// <summary>The shop's file; a new one starts with sample orders.</summary>
public sealed class ShopStore(string path, TimeProvider time) : JsonFile<ShopState>(path, () => ShopSeed.Create(time.GetLocalNow()));

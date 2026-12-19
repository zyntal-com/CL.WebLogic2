using CL.WebLogic.Auth.Users;

namespace CL.WebLogic.Tests.Auth;

/// <summary>Tenant-scoped user look-up and uniqueness (<see cref="IWebUserTenantStore"/>).</summary>
public sealed class TenantUserLookupTests
{
    private static WebUser User(string id, string? tenant) => new() { Id = id, UserName = "anna", Email = "anna@example.test", TenantId = tenant };

    [Fact]
    public async Task The_same_name_and_email_can_exist_in_two_tenants_but_not_twice_in_one()
    {
        var store = new InMemoryWebUserStore();
        Assert.True((await store.CreateAsync(User("1", "acme"), default)).IsSuccess);
        Assert.True((await store.CreateAsync(User("2", "globex"), default)).IsSuccess);
        Assert.False((await store.CreateAsync(User("3", "acme"), default)).IsSuccess);
    }

    [Fact]
    public async Task Sign_in_finds_the_tenants_own_user_first_and_falls_back_to_users_without_a_tenant()
    {
        var store = new InMemoryWebUserStore();
        await store.CreateAsync(User("1", "acme"), default);
        await store.CreateAsync(User("2", "globex"), default);
        await store.CreateAsync(User("3", null) with { UserName = "operator", Email = null }, default);

        Assert.Equal("1", (await store.FindForTenantAsync("acme", "anna", default))?.Id);
        Assert.Equal("2", (await store.FindForTenantAsync("globex", "ANNA@example.test", default))?.Id);
        Assert.Null(await store.FindForTenantAsync("initech", "anna", default));
        Assert.Equal("3", (await store.FindForTenantAsync("acme", "operator", default))?.Id);
        Assert.Null(await store.FindForTenantAsync(null, "anna", default));
    }

    [Fact]
    public async Task Login_taken_checks_only_the_given_tenant()
    {
        var store = new InMemoryWebUserStore();
        await store.CreateAsync(User("1", "acme"), default);
        Assert.True(await store.LoginTakenInScopeAsync("acme", "anna", null, default));
        Assert.False(await store.LoginTakenInScopeAsync("acme", "anna", "1", default));
        Assert.False(await store.LoginTakenInScopeAsync("globex", "anna", null, default));
    }

    [Fact]
    public async Task Listing_returns_only_the_users_of_one_tenant_filtered_and_ordered()
    {
        var store = new InMemoryWebUserStore();
        await store.CreateAsync(User("1", "acme") with { UserName = "zed", Email = "zed@example.test" }, default);
        await store.CreateAsync(User("2", "acme") with { UserName = "amy", Email = "amy@example.test" }, default);
        await store.CreateAsync(User("3", "globex"), default);

        Assert.Equal(["amy", "zed"], (await store.ListAsync("acme", null, 0, 50, default)).Select(u => u.UserName));
        Assert.Equal(["zed"], (await store.ListAsync("acme", "ZED@", 0, 50, default)).Select(u => u.UserName));
        Assert.Single(await store.ListAsync("globex", null, 0, 50, default));
        Assert.Empty(await store.ListAsync(null, null, 0, 50, default));
    }
}

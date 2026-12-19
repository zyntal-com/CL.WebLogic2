using CL.WebLogic.Configuration.Models;
using CL.WebLogic.Security.Models;

namespace CL.WebLogic.Tests.Security;

/// <summary>Which rate-limit policies the compiled security settings hold.</summary>
public sealed class RateLimitPolicySettingsTests
{
    [Fact]
    public void A_config_that_lists_only_its_own_policies_keeps_the_built_in_ones()
    {
        var config = new WebLogicConfig();
        config.Security.RateLimits.Policies = [new RateLimitPolicyConfig { Name = "shop", Permits = 5, WindowSeconds = 60 }];

        var policies = WebSecuritySettings.Compile(config, 1).RateLimitPolicies;

        Assert.Contains("shop", policies.Keys);
        Assert.Contains("login", policies.Keys);
        Assert.Contains("api", policies.Keys);
        Assert.Contains("forms", policies.Keys);
    }

    [Fact]
    public void A_listed_built_in_policy_replaces_its_default()
    {
        var config = new WebLogicConfig();
        config.Security.RateLimits.Policies = [new RateLimitPolicyConfig { Name = "LOGIN", Permits = 3, WindowSeconds = 60 }];

        var login = WebSecuritySettings.Compile(config, 1).RateLimitPolicies["login"];

        Assert.Equal(3, login.Capacity);
    }
}

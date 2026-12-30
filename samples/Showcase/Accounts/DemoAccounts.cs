using CL.WebLogic.Auth.Accounts;
using CL.WebLogic.Auth.Users;

namespace Showcase.Accounts;

/// <summary>
/// The two made-up people of a Development run. Accounts live in memory and are gone at the next start; in any other
/// environment nobody is created, so nobody can sign in.
/// </summary>
public sealed class DemoAccounts : IHostedService
{
    /// <summary>The password of both, shown on the sign-in page of a Development run.</summary>
    public const string Password = "harbour-demo-password";

    private readonly WebAccountService _accounts;
    private readonly IWebUserStore _users;

    /// <summary>Creates the seeder.</summary>
    public DemoAccounts(WebAccountService accounts, IWebUserStore users)
    {
        _accounts = accounts;
        _users = users;
    }

    /// <inheritdoc/>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        foreach (var (name, group) in new[] { ("ada", "admins"), ("ben", "members") })
        {
            if (await _users.FindByLoginAsync(name, cancellationToken).ConfigureAwait(false) is not null)
                continue;
            var created = await _accounts.RegisterAsync(new WebRegistration
            {
                UserName = name, Email = name + "@example.test", Password = Password, Groups = [group],
                EmailConfirmed = true, SendVerificationEmail = false
            }, cancellationToken).ConfigureAwait(false);
            if (created.IsFailure)
                throw new InvalidOperationException("The demo account could not be made: " + created.Error!.Message);
        }
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

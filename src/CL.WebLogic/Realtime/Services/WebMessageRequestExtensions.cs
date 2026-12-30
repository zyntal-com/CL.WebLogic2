using CL.WebLogic.Realtime.Models;
using CL.WebLogic.Runtime.Models;
using CodeLogic.Core.Results;

namespace CL.WebLogic.Realtime.Services;

/// <summary>Receiving a written message and pushing it to the people in the conversation.</summary>
public static class WebMessageRequestExtensions
{
    private const int MaxParticipants = 100;
    private const int MaxNameLength = 200;

    /// <summary>
    /// Reads a message posted as a form (fields <c>text</c>, <c>thread</c>, <c>to</c>, <c>subject</c>, as the UI kit's
    /// message forms send them) or as a JSON object with the same names.
    /// </summary>
    /// <returns>The message, or a validation error with a message that may be shown.</returns>
    public static async Task<Result<WebMessage>> ReadMessageAsync(this WebRequestContext request, WebMessageRules? rules, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        rules ??= new WebMessageRules();
        Body body;
        if (request.HttpContext.Request.HasFormContentType)
        {
            var form = await request.ReadFormAsync(cancellationToken).ConfigureAwait(false);
            body = new Body(form["text"], form["thread"], form["to"], form["subject"]);
        }
        else
        {
            var binding = await request.BindJsonAsync<Body>(cancellationToken).ConfigureAwait(false);
            if (binding is not { IsValid: true, Model: { } read })
                return Invalid("The message could not be read.");
            body = read;
        }

        var text = (body.Text ?? "").ReplaceLineEndings("\n").Trim();
        if (text.Length == 0)
            return Invalid("Write something first.");
        if (text.Length > rules.MaxTextLength)
            return Invalid($"Write at most {rules.MaxTextLength} characters.");
        if (text.Any(c => char.IsControl(c) && c is not ('\n' or '\t')))
            return Invalid("The message could not be read.");
        var subject = Line(body.Subject);
        if (!Fits(subject, rules.MaxSubjectLength) || !Fits(Line(body.Thread), MaxNameLength) || !Fits(Line(body.To), MaxNameLength))
            return Invalid("The message could not be read.");
        return Result<WebMessage>.Success(new WebMessage(text, Line(body.Thread), Line(body.To), subject));

        static string? Line(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        static bool Fits(string? value, int max) => value is null || (value.Length <= max && !value.Any(char.IsControl));
        static Result<WebMessage> Invalid(string message) => Result<WebMessage>.Failure(Error.Validation(WebMessageErrorCodes.Invalid, message));
    }

    /// <summary>
    /// Pushes <paramref name="data"/> over realtime to everyone in a conversation, the sender included (their other
    /// windows follow), in the request's tenant. Nothing is sent unless the signed-in sender is one of
    /// <paramref name="participants"/>. Save the message first: realtime reaches only who is connected.
    /// </summary>
    /// <param name="request">The sender's request.</param>
    /// <param name="participants">
    /// The user ids of the conversation, from the app's own store, never from the request. At most 100: for larger
    /// audiences publish to a group or permission with <see cref="WebRealtimeHub"/>. Pass an empty list for an unknown conversation.
    /// </param>
    /// <param name="type">The realtime type, such as <c>app.message</c>.</param>
    /// <param name="data">What they receive: map it explicitly.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <exception cref="ArgumentException">More than 100 participants.</exception>
    public static async Task<Result> PushMessageAsync(
        this WebRequestContext request, IReadOnlyCollection<string> participants, string type, object? data, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(participants);
        var users = participants.Where(id => !string.IsNullOrEmpty(id)).ToHashSet(StringComparer.Ordinal);
        if (users.Count > MaxParticipants)
            throw new ArgumentException($"A message goes to at most {MaxParticipants} users; publish to a group instead.", nameof(participants));
        if (request.Identity is not { IsAuthenticated: true, UserId: { Length: > 0 } sender })
            return Result.Failure(Error.Unauthorized(WebMessageErrorCodes.SignInRequired, "Sign in to write."));
        if (!users.Contains(sender))
            return Result.Failure(Error.NotFound(WebMessageErrorCodes.NoConversation, "That conversation does not exist."));

        var hub = request.GetRequiredService<WebRealtimeHub>();
        var tenant = request.Security.TenantId ?? request.Identity.TenantId;
        foreach (var user in users)
        {
            var audience = WebRealtimeAudience.User(user);
            await (tenant is { Length: > 0 }
                ? hub.PublishToTenantAsync(tenant, type, data, audience, cancellationToken: cancellationToken)
                : hub.PublishAsync(type, data, audience, cancellationToken: cancellationToken)).ConfigureAwait(false);
        }
        return Result.Success();
    }

    private sealed record Body(string? Text, string? Thread, string? To, string? Subject);
}

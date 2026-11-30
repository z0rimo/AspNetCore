using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Primitives;

namespace Zolab.AspNetCore.Authentication.Internal;

/// <summary>
/// Builds failures from values this library controls. Provider text is never copied: it can repeat a secret in a
/// form that cannot be recognised.
/// </summary>
internal static class SafeFailure
{
    // RFC 6749 sections 4.1.2.1 and 5.2, plus the OpenID Connect values Kakao documents for prompt=none.
    private static readonly string[] KnownErrors =
    [
        "access_denied", "consent_required", "interaction_required", "invalid_client", "invalid_grant",
        "invalid_request", "invalid_scope", "login_required", "server_error", "temporarily_unavailable",
        "unauthorized_client", "unsupported_grant_type", "unsupported_response_type",
    ];

    public static string Classify(string? error) =>
        Array.IndexOf(KnownErrors, error) >= 0 ? error! : "unrecognized_error";

    public static AuthenticationFailureException Create(string message, string classification)
    {
        var exception = new AuthenticationFailureException(message);
        exception.Data["error"] = classification;
        return exception;
    }

    /// <summary>
    /// Replaces the base handler's failure for an error returned on the callback, which carries the query text.
    /// Results from the state and correlation checks, and handled access denials, pass through.
    /// </summary>
    public static HandleRequestResult SanitizeCallback(string providerName, StringValues error, HandleRequestResult result)
    {
        if (StringValues.IsNullOrEmpty(error) || result.Failure?.Data.Contains("error") != true)
        {
            return result;
        }

        var classification = Classify(error.ToString());
        return HandleRequestResult.Fail(
            Create($"{providerName} authorization failure: {classification}.", classification), result.Properties);
    }
}

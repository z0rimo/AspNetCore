using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OAuth;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Zolab.AspNetCore.Authentication.Naver.Authentication;

/// <summary>
/// Authentication handler for NAVER Login (OAuth 2.0 authorization code flow).
/// </summary>
public class NaverHandler : OAuthHandler<NaverOptions>
{
    /// <summary>
    /// Initializes a new instance of <see cref="NaverHandler"/>.
    /// </summary>
    public NaverHandler(IOptionsMonitor<NaverOptions> options, ILoggerFactory logger, UrlEncoder encoder) : base(options, logger, encoder)
    { }

    /// <inheritdoc />
    protected override string BuildChallengeUrl(AuthenticationProperties properties, string redirectUri)
        // NAVER documents no scope parameter; the base handler writes an empty one.
        => base.BuildChallengeUrl(properties, redirectUri).Replace("&scope=&", "&");

    /// <summary>
    /// Exchanges the authorization code. NAVER requires <c>state</c> on this request, which the base handler does not send.
    /// </summary>
    protected override async Task<OAuthTokenResponse> ExchangeCodeAsync(OAuthCodeExchangeContext context)
    {
        var parameters = new Dictionary<string, string>
        {
            { "grant_type", "authorization_code" },
            { "client_id", Options.ClientId },
            { "client_secret", Options.ClientSecret },
            { "redirect_uri", context.RedirectUri },
            { "code", context.Code },
            // The base handler has already validated this value and its correlation cookie.
            { "state", Request.Query["state"].ToString() },
        };

        // Present only when the application turned UsePkce on.
        if (context.Properties.Items.TryGetValue(OAuthConstants.CodeVerifierKey, out var codeVerifier))
        {
            parameters.Add(OAuthConstants.CodeVerifierKey, codeVerifier!);
            context.Properties.Items.Remove(OAuthConstants.CodeVerifierKey);
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, Options.TokenEndpoint);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Content = new FormUrlEncodedContent(parameters);
        request.Version = Backchannel.DefaultRequestVersion;

        using var response = await Backchannel.SendAsync(request, Context.RequestAborted);
        var body = await response.Content.ReadAsStringAsync(Context.RequestAborted);

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(body);
        }
        catch (JsonException)
        {
            return TokenFailure(response, "the response was not valid JSON");
        }

        // NAVER reports errors in the body, so a success status alone is not enough.
        var root = document.RootElement;
        var isObject = root.ValueKind == JsonValueKind.Object;
        string? error = null;
        if (isObject && root.TryGetProperty("error", out var errorElement))
        {
            error = errorElement.ToString();
        }

        if (response.IsSuccessStatusCode && isObject && error is null)
        {
            // The token response now owns the document.
            return OAuthTokenResponse.Success(document);
        }

        document.Dispose();
        return TokenFailure(response, error ?? "unexpected response");
    }

    private static OAuthTokenResponse TokenFailure(HttpResponseMessage response, string reason)
    {
        // Never include the response body: it can carry tokens.
        const int maxReasonLength = 100;
        if (reason.Length > maxReasonLength)
        {
            reason = reason[..maxReasonLength];
        }

        return OAuthTokenResponse.Failed(new AuthenticationFailureException(
            $"NAVER token endpoint failure (status {(int)response.StatusCode}): {reason}."));
    }

    /// <inheritdoc />
    protected override async Task<AuthenticationTicket> CreateTicketAsync(
        ClaimsIdentity identity,
        AuthenticationProperties properties,
        OAuthTokenResponse tokens)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Options.UserInformationEndpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Version = Backchannel.DefaultRequestVersion;

        using var response = await Backchannel.SendAsync(request, Context.RequestAborted);
        if (!response.IsSuccessStatusCode)
        {
            // The status code only: the body may echo request or account data.
            Logger.LogError("Failed to retrieve Naver user information. Status code: {StatusCode}.", (int)response.StatusCode);
            throw new HttpRequestException("Failed to retrieve Naver user information.", null, response.StatusCode);
        }

        using var payload = Parse(await response.Content.ReadAsStringAsync(Context.RequestAborted));

        // Never sign in without the provider's identifier for the user.
        if (!IsSuccessfulProfile(payload.RootElement))
        {
            throw new AuthenticationFailureException("The Naver user information response was not usable.");
        }

        // Create the context and run claim actions to map the claims from the Naver response.
        var context = new OAuthCreatingTicketContext(new ClaimsPrincipal(identity), properties, Context, Scheme, Options, Backchannel, tokens, payload.RootElement);
        context.RunClaimActions();

        // Allow additional custom processing via event hooks.
        await Events.CreatingTicket(context);

        return new AuthenticationTicket(context.Principal!, context.Properties, Scheme.Name);
    }

    private static JsonDocument Parse(string body)
    {
        try
        {
            return JsonDocument.Parse(body);
        }
        catch (JsonException)
        {
            // The parser's message quotes the response, so it is deliberately not attached.
            throw new AuthenticationFailureException("The Naver user information response was not valid JSON.");
        }
    }

    // The profile API wraps the user in "response" and reports success with resultcode "00".
    private static bool IsSuccessfulProfile(JsonElement root) =>
        root.ValueKind == JsonValueKind.Object &&
        root.TryGetProperty("resultcode", out var code) &&
        code.ValueKind == JsonValueKind.String &&
        code.GetString() == "00" &&
        root.TryGetProperty("response", out var user) &&
        HasIdentifier(user);

    private static bool HasIdentifier(JsonElement element) =>
        element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty("id", out var id) &&
        (id.ValueKind == JsonValueKind.Number ||
         (id.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(id.GetString())));
}

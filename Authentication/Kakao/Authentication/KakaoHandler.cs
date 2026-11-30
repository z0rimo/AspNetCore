using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OAuth;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Zolab.AspNetCore.Authentication.Internal;
using Zolab.AspNetCore.Authentication.OAuth.Helpers;

namespace Zolab.AspNetCore.Authentication.Kakao.Authentication;

/// <summary>
/// Authentication handler for Kakao Login (OAuth 2.0 authorization code flow).
/// </summary>
public class KakaoHandler : OAuthHandler<KakaoOptions>
{
    /// <summary>
    /// Initializes a new instance of <see cref="KakaoHandler"/>.
    /// </summary>
    public KakaoHandler(IOptionsMonitor<KakaoOptions> options, ILoggerFactory logger, UrlEncoder encoder) : base(options, logger, encoder)
    { }

    /// <inheritdoc />
    protected override Task<OAuthTokenResponse> ExchangeCodeAsync(OAuthCodeExchangeContext context) =>
        TokenExchange.SendAsync(Backchannel, "Kakao", Options.TokenEndpoint,
            TokenExchange.CreateParameters(Options, context), Context.RequestAborted);

    /// <inheritdoc />
    protected override async Task<HandleRequestResult> HandleRemoteAuthenticateAsync() =>
        SafeFailure.SanitizeCallback("Kakao", Request.Query["error"], await base.HandleRemoteAuthenticateAsync());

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

        const string description = "Kakao user information";
        using var response = await SafeHttp.SendAsync(Backchannel, request, description, Context.RequestAborted);
        if (!response.IsSuccessStatusCode)
        {
            // The status code only: the body may echo request or account data.
            Logger.LogError("Failed to retrieve Kakao user information. Status code: {StatusCode}.", (int)response.StatusCode);
            throw new HttpRequestException("Failed to retrieve Kakao user information.", null, response.StatusCode);
        }

        using var payload = Parse(await SafeHttp.ReadAsync(response, description, Context.RequestAborted));

        // Never sign in without the provider's identifier for the user.
        if (!HasIdentifier(payload.RootElement))
        {
            throw new AuthenticationFailureException("The Kakao user information response was not usable.");
        }

        // Create the context and run claim actions to map the claims from the Kakao response.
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
            throw new AuthenticationFailureException("The Kakao user information response was not valid JSON.");
        }
    }


    private static bool HasIdentifier(JsonElement element) =>
        element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty("id", out var id) &&
        (id.ValueKind == JsonValueKind.Number ||
         (id.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(id.GetString())));

    /// <inheritdoc />
    protected override string BuildChallengeUrl(AuthenticationProperties properties, string redirectUri)
    {
        // Taken before the base call so that they are not also stored in the protected state.
        var extra = new Dictionary<string, string>();
        QueryStringHelper.AddQueryString(extra, properties, KakaoChallengeProperties.PromptParameterKey);
        QueryStringHelper.AddQueryString(extra, properties, KakaoChallengeProperties.NonceParameterKey);

        // The base handler provides scope, state, PKCE and AdditionalAuthorizationParameters.
        // It always writes "scope", even when there is nothing to request.
        var url = base.BuildChallengeUrl(properties, redirectUri).Replace("&scope=&", "&");

        return QueryHelpers.AddQueryString(url, extra!);
    }

    /// <summary>
    /// Kakao expects a comma separated scope list on the authorization request.
    /// </summary>
    protected override string FormatScope(IEnumerable<string> scopes) => string.Join(",", scopes);
}

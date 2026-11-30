using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OAuth;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Zolab.AspNetCore.Authentication.Internal;

/// <summary>
/// The authorization code exchange, compiled into each provider package. It replaces the base handler's
/// version, which copies an unrecognised response body into the failure message and therefore into logs.
/// </summary>
internal static class TokenExchange
{
    public static Dictionary<string, string> CreateParameters(OAuthOptions options, OAuthCodeExchangeContext context)
    {
        var parameters = new Dictionary<string, string>
        {
            { "grant_type", "authorization_code" },
            { "client_id", options.ClientId },
            { "client_secret", options.ClientSecret },
            { "redirect_uri", context.RedirectUri },
            { "code", context.Code },
        };

        // Present only when UsePkce is on.
        if (context.Properties.Items.TryGetValue(OAuthConstants.CodeVerifierKey, out var codeVerifier))
        {
            parameters.Add(OAuthConstants.CodeVerifierKey, codeVerifier!);
            context.Properties.Items.Remove(OAuthConstants.CodeVerifierKey);
        }

        return parameters;
    }

    public static async Task<OAuthTokenResponse> SendAsync(HttpClient backchannel, string providerName,
        string tokenEndpoint, Dictionary<string, string> parameters, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, tokenEndpoint);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Content = new FormUrlEncodedContent(parameters);
        request.Version = backchannel.DefaultRequestVersion;

        using var response = await backchannel.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);

        JsonDocument? document = null;
        try
        {
            document = JsonDocument.Parse(body);
        }
        catch (JsonException)
        {
            // Reported below without the body.
        }

        if (document?.RootElement.ValueKind == JsonValueKind.Object)
        {
            // With an "error" member the framework builds its standard failure, including Exception.Data.
            // The token response owns the document from here.
            var hasError = document.RootElement.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String;
            if (hasError || response.IsSuccessStatusCode)
            {
                return OAuthTokenResponse.Success(document);
            }
        }

        document?.Dispose();

        // Never include the response body: it can carry tokens or credentials.
        return OAuthTokenResponse.Failed(new AuthenticationFailureException(
            $"{providerName} token endpoint failure (status {(int)response.StatusCode})."));
    }
}

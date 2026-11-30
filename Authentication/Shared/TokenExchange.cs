using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OAuth;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Zolab.AspNetCore.Authentication.Internal;

/// <summary>
/// The authorization code exchange, compiled into each provider package. It replaces the base handler's
/// version, which can copy response content into the failure message and therefore into logs.
/// Failures carry a fixed message, an allowlisted classification and the status code.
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

        var description = $"{providerName} token endpoint";
        using var response = await SafeHttp.SendAsync(backchannel, request, description, cancellationToken);
        var body = await SafeHttp.ReadAsync(response, description, cancellationToken);
        var status = (int)response.StatusCode;

        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Object)
            {
                if (root.TryGetProperty("error", out var error) && error.ValueKind != JsonValueKind.Null)
                {
                    // Only an allowlisted classification leaves this method, never the provider's text.
                    var classification = SafeFailure.Classify(
                        error.ValueKind == JsonValueKind.String ? error.GetString() : null);
                    return OAuthTokenResponse.Failed(SafeFailure.Create(
                        $"{description} failure: {classification} (status {status}).", classification));
                }

                if (response.IsSuccessStatusCode)
                {
                    // The token response owns the document it is given, so hand over a separate one.
                    return OAuthTokenResponse.Success(JsonDocument.Parse(body));
                }
            }
        }
        catch (JsonException)
        {
            // Reported below without the body.
        }

        return OAuthTokenResponse.Failed(new AuthenticationFailureException($"{description} failure (status {status})."));
    }
}

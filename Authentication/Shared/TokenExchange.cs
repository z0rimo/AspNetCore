using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OAuth;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Zolab.AspNetCore.Authentication.Internal;

/// <summary>
/// The authorization code exchange, compiled into each provider package. It replaces the base handler's
/// version, which can copy response content into the failure message and therefore into logs.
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

        using (document)
        {
            if (document?.RootElement.ValueKind == JsonValueKind.Object)
            {
                var root = document.RootElement;
                if (root.TryGetProperty("error", out var error) && error.ValueKind != JsonValueKind.Null)
                {
                    // With an "error" member the framework builds its standard failure, including Exception.Data.
                    // It copies these fields into the message and so into logs, hence the redacted copy.
                    return OAuthTokenResponse.Success(Redact(root, parameters));
                }

                if (response.IsSuccessStatusCode)
                {
                    // The token response owns the document it is given, so hand over a separate one.
                    return OAuthTokenResponse.Success(JsonDocument.Parse(body));
                }
            }
        }

        // Never include the response body: it can carry tokens or credentials.
        return OAuthTokenResponse.Failed(new AuthenticationFailureException(
            $"{providerName} token endpoint failure (status {(int)response.StatusCode})."));
    }

    // Keeps only the standard error fields. A field that repeats anything sensitive, from the request or from
    // this response, is replaced as a whole.
    private static JsonDocument Redact(JsonElement root, Dictionary<string, string> parameters)
    {
        string[] requestKeys = ["client_secret", "code", OAuthConstants.CodeVerifierKey, "state"];
        string[] responseKeys = ["access_token", "refresh_token", "id_token"];

        var sensitive = requestKeys.Select(key => parameters.GetValueOrDefault(key))
            .Concat(responseKeys.Select(key => root.TryGetProperty(key, out var token) ? token.ToString() : null))
            .Where(value => !string.IsNullOrEmpty(value))
            .SelectMany(value => new[] { value!, Uri.EscapeDataString(value!), WebUtility.UrlEncode(value!) })
            .ToArray();

        var fields = new Dictionary<string, string>();
        foreach (var name in new[] { "error", "error_description", "error_uri" })
        {
            if (root.TryGetProperty(name, out var element) && element.ValueKind != JsonValueKind.Null)
            {
                // Strings are compared unescaped; anything else is not a valid error field and is dropped.
                var text = element.ValueKind == JsonValueKind.String ? element.GetString()! : "[redacted]";
                fields[name] = sensitive.Any(value => text.Contains(value, StringComparison.OrdinalIgnoreCase))
                    ? "[redacted]"
                    : text;
            }
        }

        return JsonSerializer.SerializeToDocument(fields);
    }
}

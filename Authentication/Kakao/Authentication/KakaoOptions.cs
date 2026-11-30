using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OAuth;
using Microsoft.AspNetCore.Http;
using System.Security.Claims;
using System.Text.Json;

namespace Zolab.AspNetCore.Authentication.Kakao.Authentication;

/// <summary>
/// Provides the configuration options needed to set up Kakao OAuth authentication in an ASP.NET Core application.
/// </summary>
public class KakaoOptions : OAuthOptions
{
    /// <summary>
    /// Initializes a new instance of the <see cref="KakaoOptions"/> class with default settings specific to Kakao's OAuth flow.
    /// </summary>
    public KakaoOptions()
    {
        // Sets the callback path where the application will receive the authorization code after the user is authenticated.
        CallbackPath = new PathString("/signin-kakao");

        // Sets the URL where users will be redirected to begin the OAuth authorization process with Kakao.
        AuthorizationEndpoint = KakaoDefaults.AuthorizationEndPoint;

        // Sets the URL used to exchange the authorization code for an access token.
        TokenEndpoint = KakaoDefaults.TokenEndPoint;

        // Sets the URL used to retrieve the authenticated user's information from Kakao.
        UserInformationEndpoint = KakaoDefaults.UserInformationEndPoint;

        // Kakao's published discovery metadata lists S256 for these authorization and token endpoints.
        UsePkce = true;

        // Maps the "id" field from the Kakao user information response to the NameIdentifier claim.
        ClaimActions.MapJsonKey(ClaimTypes.NameIdentifier, "id");

        // kakao_account.profile.nickname, present when the user agreed to share it.
        ClaimActions.MapCustomJson(ClaimTypes.Name, user =>
            TryGetAccount(user, out var account) &&
            account.TryGetProperty("profile", out var profile) &&
            profile.ValueKind == JsonValueKind.Object
                ? GetString(profile, "nickname")
                : null);

        // kakao_account.email, only when Kakao reports the address as both valid and verified.
        ClaimActions.MapCustomJson(ClaimTypes.Email, user =>
            TryGetAccount(user, out var account) &&
            IsTrue(account, "is_email_valid") &&
            IsTrue(account, "is_email_verified")
                ? GetString(account, "email")
                : null);
    }

    private static bool TryGetAccount(JsonElement user, out JsonElement account) =>
        user.TryGetProperty("kakao_account", out account) && account.ValueKind == JsonValueKind.Object;

    private static bool IsTrue(JsonElement element, string key) =>
        element.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.True;

    private static string? GetString(JsonElement element, string key) =>
        element.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}

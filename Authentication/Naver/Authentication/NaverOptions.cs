using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OAuth;
using Microsoft.AspNetCore.Http;
using System.Security.Claims;

namespace Zolab.AspNetCore.Authentication.Naver.Authentication;

/// <summary>
/// Provides the configuration options needed to set up Naver OAuth authentication in an ASP.NET Core application.
/// </summary>
public class NaverOptions : OAuthOptions
{
    /// <summary>
    /// Initializes a new instance of the <see cref="NaverOptions"/> class with NAVER Login defaults.
    /// </summary>
    public NaverOptions()
    {
        // Sets the callback path where the application will receive the authorization code after the user is authenticated.
        CallbackPath = new PathString("/signin-naver");

        // Sets the URL where users will be redirected to begin the OAuth authorization process with NAVER.
        AuthorizationEndpoint = NaverDefaults.AuthorizationEndPoint;

        // Sets the URL used to exchange the authorization code for an access token.
        TokenEndpoint = NaverDefaults.TokenEndPoint;

        // Sets the URL used to retrieve the authenticated user's information from NAVER.
        UserInformationEndpoint = NaverDefaults.UserInformationEndPoint;

        // Maps the "id" field from the nested "response" JSON object in the Naver user information response 
        // to the NameIdentifier claim. This will be used as the unique identifier for the authenticated user.
        ClaimActions.MapJsonSubKey(ClaimTypes.NameIdentifier, "response", "id");

        // Maps the "name" field from the nested "response" JSON object in the Naver user information response 
        // to the Name claim. This represents the user's name in the application.
        ClaimActions.MapJsonSubKey(ClaimTypes.Name, "response", "name");

        // Maps the "email" field from the nested "response" JSON object in the Naver user information response 
        // to the Email claim. NAVER publishes no verification flag for this contact address:
        // do not use it to identify or link accounts.
        ClaimActions.MapJsonSubKey(ClaimTypes.Email, "response", "email");
    }
}

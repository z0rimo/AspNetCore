using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OAuth;
using Zolab.AspNetCore.Authentication.Naver.Authentication;
using Zolab.AspNetCore.Authentication.Naver.Extensions;

namespace Zolab.AspNetCore.Authentication.OAuth.Tests;

public class NaverTests
{
    private static OAuthFlowHarness Create(Action<OAuthOptions>? configure = null,
        string userBody = """{"resultcode":"00","message":"success","response":{"id":"naver-user-id"}}""") =>
        new((auth, o) => auth.AddNaver(options => o(options)), "Naver", configure,
            provider: new FakeProvider { UserBody = userBody });

    [Fact]
    public void Defaults_match_the_documented_endpoints()
    {
        var options = new NaverOptions();

        Assert.Equal("https://nid.naver.com/oauth2.0/authorize", options.AuthorizationEndpoint);
        Assert.Equal("https://nid.naver.com/oauth2.0/token", options.TokenEndpoint);
        Assert.Equal("https://openapi.naver.com/v1/nid/me", options.UserInformationEndpoint);
        Assert.Equal("/signin-naver", options.CallbackPath);
        Assert.Empty(options.Scope);
        Assert.False(options.UsePkce);
    }

    [Fact]
    public async Task Token_request_carries_the_state_that_NAVER_requires()
    {
        using var harness = Create();

        var (challenge, result) = await harness.SignInAsync("/signin-naver");

        Assert.Equal(HttpStatusCode.OK, result.Status);
        var form = harness.Provider.Requests.First().Form;
        Assert.Equal(challenge.Query["state"], form["state"]);
        Assert.Equal("fake-client-id", form["client_id"]);
        Assert.False(form.ContainsKey("code_verifier"));
    }

    [Fact]
    public async Task Maps_id_name_and_email_from_the_response_object()
    {
        using var harness = Create(userBody: """
            {"resultcode":"00","message":"success",
             "response":{"id":"abc","name":"tester","email":"user@example.com","nickname":"nick"}}
            """);

        var (_, result) = await harness.SignInAsync("/signin-naver");

        Assert.Equal("abc", OAuthFlowHarness.Claim(result, ClaimTypes.NameIdentifier));
        Assert.Equal("tester", OAuthFlowHarness.Claim(result, ClaimTypes.Name));
        Assert.Equal("user@example.com", OAuthFlowHarness.Claim(result, ClaimTypes.Email));
    }

    [Fact]
    public async Task Fields_the_user_did_not_share_produce_no_claims()
    {
        using var harness = Create();

        var (_, result) = await harness.SignInAsync("/signin-naver");

        Assert.Equal("naver-user-id", OAuthFlowHarness.Claim(result, ClaimTypes.NameIdentifier));
        Assert.Null(OAuthFlowHarness.Claim(result, ClaimTypes.Name));
        Assert.Null(OAuthFlowHarness.Claim(result, ClaimTypes.Email));
    }

    [Fact]
    public async Task Legacy_scope_challenge_property_is_not_sent()
    {
#pragma warning disable CS0618 // The obsolete property must stay harmless for existing callers.
        using var harness = new OAuthFlowHarness((auth, o) => auth.AddNaver(options => o(options)), "Naver",
            createProperties: () => new NaverChallengeProperties { Scope = "profile" });
#pragma warning restore CS0618

        Assert.False((await harness.ChallengeAsync()).Query.ContainsKey("scope"));
    }

    [Fact]
    public async Task Explicitly_configured_scope_is_still_sent()
    {
        using var harness = Create(o => o.Scope.Add("custom"));

        Assert.Equal("custom", (await harness.ChallengeAsync()).Query["scope"]);
    }
}

using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OAuth;
using Zolab.AspNetCore.Authentication.Kakao.Authentication;
using Zolab.AspNetCore.Authentication.Kakao.Extensions;

namespace Zolab.AspNetCore.Authentication.OAuth.Tests;

public class KakaoTests
{
    private static OAuthFlowHarness Create(Action<OAuthOptions>? configure = null,
        Action<AuthenticationProperties>? challenge = null, Func<AuthenticationProperties>? properties = null,
        string userBody = """{"id":1234567890}""") =>
        new((auth, o) => auth.AddKakao(options => o(options)), "Kakao", configure, challenge, properties,
            new FakeProvider { UserBody = userBody });

    [Fact]
    public void Defaults_match_the_documented_endpoints()
    {
        var options = new KakaoOptions();

        Assert.Equal("https://kauth.kakao.com/oauth/authorize", options.AuthorizationEndpoint);
        Assert.Equal("https://kauth.kakao.com/oauth/token", options.TokenEndpoint);
        Assert.Equal("https://kapi.kakao.com/v2/user/me", options.UserInformationEndpoint);
        Assert.Equal("/signin-kakao", options.CallbackPath);
        Assert.Empty(options.Scope);
        Assert.True(options.UsePkce);
    }

    [Fact]
    public async Task Pkce_is_on_by_default_and_can_be_turned_off()
    {
        using var on = Create();
        using var off = Create(o => o.UsePkce = false);

        Assert.Equal("S256", (await on.ChallengeAsync()).Query["code_challenge_method"]);
        var (challenge, result) = await off.SignInAsync("/signin-kakao");

        Assert.False(challenge.Query.ContainsKey("code_challenge"));
        Assert.False(off.Provider.Requests.First().Form.ContainsKey("code_verifier"));
        Assert.Equal(HttpStatusCode.OK, result.Status);
    }

    [Fact]
    public async Task Configured_scopes_are_comma_separated()
    {
        using var harness = Create(o =>
        {
            o.Scope.Add("account_email");
            o.Scope.Add("profile_nickname");
        });

        Assert.Equal("account_email,profile_nickname", (await harness.ChallengeAsync()).Query["scope"]);
    }

    [Fact]
    public async Task Per_challenge_scope_prompt_and_nonce_are_sent()
    {
        using var harness = Create(properties: () => new KakaoChallengeProperties
        {
            Scope = ["account_email", "gender"],
            Prompt = "login",
            Nonce = "n-1",
        });

        var query = (await harness.ChallengeAsync()).Query;

        Assert.Equal("account_email,gender", query["scope"]);
        Assert.Equal("login", query["prompt"]);
        Assert.Equal("n-1", query["nonce"]);
    }

    [Fact]
    public async Task Prompt_given_as_an_item_is_sent_and_removed_from_the_stored_state()
    {
        using var harness = Create(challenge: p => p.Items["prompt"] = "select_account");

        var (challenge, result) = await harness.SignInAsync("/signin-kakao");

        Assert.Equal("select_account", challenge.Query["prompt"]);
        Assert.False(result.Ticket!.Properties.Items.ContainsKey("prompt"));
    }

    [Fact]
    public async Task Maps_id_nickname_and_verified_email()
    {
        using var harness = Create(userBody: """
            {"id":1234567890,"kakao_account":{"profile":{"nickname":"tester"},
             "email":"user@example.com","is_email_valid":true,"is_email_verified":true}}
            """);

        var (_, result) = await harness.SignInAsync("/signin-kakao");

        Assert.Equal("1234567890", OAuthFlowHarness.Claim(result, ClaimTypes.NameIdentifier));
        Assert.Equal("tester", OAuthFlowHarness.Claim(result, ClaimTypes.Name));
        Assert.Equal(["user@example.com"], OAuthFlowHarness.Claims(result, ClaimTypes.Email));
    }

    [Theory]
    [InlineData("""{"email":"user@example.com","is_email_valid":false,"is_email_verified":true}""")]
    [InlineData("""{"email":"user@example.com","is_email_valid":true,"is_email_verified":false}""")]
    [InlineData("""{"email":"user@example.com","is_email_verified":true}""")]
    [InlineData("""{"email":"user@example.com","is_email_valid":true}""")]
    [InlineData("""{"email":"user@example.com","is_email_valid":"true","is_email_verified":"true"}""")]
    [InlineData("""{"email":"user@example.com"}""")]
    [InlineData("""{"email":"","is_email_valid":true,"is_email_verified":true}""")]
    [InlineData("""{"email":123,"is_email_valid":true,"is_email_verified":true}""")]
    [InlineData("""{"email_needs_agreement":true}""")]
    [InlineData("""{"profile":null}""")]
    [InlineData("""{"profile":{"nickname":null}}""")]
    [InlineData("null")]
    [InlineData("\"unexpected\"")]
    public async Task Unverified_or_malformed_account_data_yields_no_email_or_name(string account)
    {
        using var harness = Create(userBody: $$"""{"id":1,"kakao_account":{{account}}}""");

        var (_, result) = await harness.SignInAsync("/signin-kakao");

        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Null(OAuthFlowHarness.Claim(result, ClaimTypes.Email));
        Assert.Null(OAuthFlowHarness.Claim(result, ClaimTypes.Name));
    }

    [Fact]
    public async Task User_cancel_is_reported_as_access_denied()
    {
        var denied = false;
        using var harness = Create(o => o.Events.OnAccessDenied = context =>
        {
            denied = true;
            return Task.CompletedTask;
        });
        var challenge = await harness.ChallengeAsync();

        var result = await harness.CallbackAsync("/signin-kakao",
            new() { ["error"] = "access_denied", ["state"] = challenge.Query["state"] }, challenge.Cookies);

        Assert.True(denied);
        Assert.Null(result.Ticket);
        Assert.Empty(harness.Provider.Requests);
    }
}

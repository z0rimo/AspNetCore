using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OAuth;
using Zolab.AspNetCore.Authentication.Kakao.Extensions;
using Zolab.AspNetCore.Authentication.Naver.Extensions;

namespace Zolab.AspNetCore.Authentication.OAuth.Tests;

/// <summary>Behaviour every provider handler must have.</summary>
public class SharedFlowTests
{
    public static TheoryData<string> Providers => new() { "Kakao", "Naver" };

    private static string CallbackPath(string provider) => $"/signin-{provider.ToLowerInvariant()}";

    private static OAuthFlowHarness Create(string provider, Action<OAuthOptions>? configure = null, FakeProvider? fake = null)
    {
        fake ??= new FakeProvider();
        fake.UserBody = provider == "Kakao"
            ? """{"id":1234567890}"""
            : """{"resultcode":"00","message":"success","response":{"id":"naver-user-id"}}""";
        return provider == "Kakao"
            ? new OAuthFlowHarness((auth, o) => auth.AddKakao(options => o(options)), provider, configure, provider: fake)
            : new OAuthFlowHarness((auth, o) => auth.AddNaver(options => o(options)), provider, configure, provider: fake);
    }

    private static void AssertNoSecrets(string text)
    {
        Assert.DoesNotContain(FakeProvider.AccessToken, text);
        Assert.DoesNotContain(FakeProvider.RefreshToken, text);
        Assert.DoesNotContain(FakeProvider.ClientSecret, text);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Challenge_sends_code_request_with_state_and_correlation_cookie(string provider)
    {
        using var harness = Create(provider);

        var challenge = await harness.ChallengeAsync();

        Assert.Equal("code", challenge.Query["response_type"]);
        Assert.Equal("fake-client-id", challenge.Query["client_id"]);
        Assert.Equal($"https://app.example{CallbackPath(provider)}", challenge.Query["redirect_uri"]);
        Assert.NotEmpty(challenge.Query["state"]);
        Assert.Contains(".AspNetCore.Correlation.", challenge.Cookies);
        Assert.DoesNotContain("client_secret", challenge.Location.Query);
        Assert.False(challenge.Query.ContainsKey("scope"), "An empty scope parameter must not be sent.");
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Successful_sign_in_uses_the_access_token_as_a_bearer_header(string provider)
    {
        using var harness = Create(provider);

        var (_, result) = await harness.SignInAsync(CallbackPath(provider));

        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.NotNull(OAuthFlowHarness.Claim(result, ClaimTypes.NameIdentifier));
        var user = harness.Provider.Requests.Last();
        Assert.Equal($"Bearer {FakeProvider.AccessToken}", user.Authorization);
        Assert.DoesNotContain(FakeProvider.AccessToken, user.Uri.ToString());
        var token = harness.Provider.Requests.First();
        Assert.Equal(HttpMethod.Post, token.Method);
        Assert.Empty(token.Uri.Query);
        Assert.Equal(FakeProvider.ClientSecret, token.Form["client_secret"]);
        Assert.Equal("authorization_code", token.Form["grant_type"]);
        Assert.Equal("fake-code", token.Form["code"]);
        Assert.Equal($"https://app.example{CallbackPath(provider)}", token.Form["redirect_uri"]);
        AssertNoSecrets(harness.Logs.Text);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Tokens_are_stored_only_when_the_application_asks(string provider)
    {
        using var notSaving = Create(provider);
        using var saving = Create(provider, o => o.SaveTokens = true);

        var (_, withoutTokens) = await notSaving.SignInAsync(CallbackPath(provider));
        var (_, withTokens) = await saving.SignInAsync(CallbackPath(provider));

        Assert.Null(withoutTokens.Ticket!.Properties.GetTokenValue("access_token"));
        Assert.Equal(FakeProvider.AccessToken, withTokens.Ticket!.Properties.GetTokenValue("access_token"));
        Assert.NotNull(withTokens.Ticket.Properties.GetTokenValue("expires_at"));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Callback_with_tampered_state_is_rejected_before_any_token_request(string provider)
    {
        using var harness = Create(provider);
        var challenge = await harness.ChallengeAsync();

        var result = await harness.CallbackAsync(CallbackPath(provider),
            new() { ["code"] = "fake-code", ["state"] = challenge.Query["state"] + "x" }, challenge.Cookies);

        Assert.Equal(HttpStatusCode.BadRequest, result.Status);
        Assert.Null(result.Ticket);
        Assert.Empty(harness.Provider.Requests);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Callback_without_the_correlation_cookie_is_rejected(string provider)
    {
        using var harness = Create(provider);
        var challenge = await harness.ChallengeAsync();

        var result = await harness.CallbackAsync(CallbackPath(provider),
            new() { ["code"] = "fake-code", ["state"] = challenge.Query["state"] }, cookies: null);

        Assert.Equal(HttpStatusCode.BadRequest, result.Status);
        Assert.Contains("Correlation failed", result.Failure);
        Assert.Empty(harness.Provider.Requests);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Callback_without_a_code_is_rejected(string provider)
    {
        using var harness = Create(provider);
        var challenge = await harness.ChallengeAsync();

        var result = await harness.CallbackAsync(CallbackPath(provider),
            new() { ["state"] = challenge.Query["state"] }, challenge.Cookies);

        Assert.Equal(HttpStatusCode.BadRequest, result.Status);
        Assert.Empty(harness.Provider.Requests);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Provider_error_redirect_fails_without_calling_the_token_endpoint(string provider)
    {
        using var harness = Create(provider);
        var challenge = await harness.ChallengeAsync();

        var result = await harness.CallbackAsync(CallbackPath(provider),
            new() { ["error"] = "server_error", ["error_description"] = "broken", ["state"] = challenge.Query["state"] },
            challenge.Cookies);

        Assert.Equal(HttpStatusCode.BadRequest, result.Status);
        Assert.Contains("server_error", result.Failure);
        Assert.Empty(harness.Provider.Requests);
    }

    // Every failing body carries secrets, so that echoing any of it would be caught.
    private const string Leaky = $"{FakeProvider.AccessToken} {FakeProvider.RefreshToken} {FakeProvider.ClientSecret}";

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, $$"""{"error":"invalid_grant","error_description":"bad code","debug":"{{Leaky}}"}""")]
    [InlineData(HttpStatusCode.OK, $$"""{"error":"invalid_request","access_token":"{{FakeProvider.AccessToken}}","debug":"{{Leaky}}"}""")]
    [InlineData(HttpStatusCode.BadRequest, $$"""{"msg":"{{Leaky}}","code":-401}""")]
    [InlineData(HttpStatusCode.InternalServerError, $$"""{"access_token":"{{FakeProvider.AccessToken}}","debug":"{{Leaky}}"}""")]
    [InlineData(HttpStatusCode.InternalServerError, $"<html>{Leaky}</html>")]
    [InlineData(HttpStatusCode.OK, Leaky)]
    [InlineData(HttpStatusCode.OK, $"""["{Leaky}"]""")]
    [InlineData(HttpStatusCode.OK, $$"""{"debug":"{{Leaky}}"}""")]
    public async Task Token_endpoint_failures_do_not_sign_in_and_leak_nothing(HttpStatusCode status, string body)
    {
        foreach (var provider in new[] { "Kakao", "Naver" })
        {
            using var harness = Create(provider, o => o.UsePkce = true,
                new FakeProvider { TokenStatus = status, TokenBody = body });

            var (_, result) = await harness.SignInAsync(CallbackPath(provider));

            Assert.Equal(HttpStatusCode.BadRequest, result.Status);
            Assert.Null(result.Ticket);
            var request = Assert.Single(harness.Provider.Requests);
            var everything = harness.Logs.Text + harness.LastFailure;
            AssertNoSecrets(everything);
            Assert.DoesNotContain(OAuthFlowHarness.AuthorizationCode, everything);
            Assert.DoesNotContain(request.Form["code_verifier"], everything);
        }
    }

    public static TheoryData<string, string, HttpStatusCode> EchoedErrors()
    {
        var data = new TheoryData<string, string, HttpStatusCode>();
        foreach (var provider in new[] { "Kakao", "Naver" })
        {
            foreach (var field in new[] { "error", "error_description", "error_uri", "error object" })
            {
                data.Add(provider, field, HttpStatusCode.OK);
                data.Add(provider, field, HttpStatusCode.BadRequest);
            }
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(EchoedErrors))]
    public async Task Secrets_echoed_in_error_fields_are_redacted(string provider, string field, HttpStatusCode status)
    {
        // A secret with characters that URL encoding changes, echoed both ways.
        const string secret = "fake secret+/=&value";
        foreach (var echoed in new[] { "client_secret", "code", "code_verifier", "encoded client_secret", "access_token", "refresh_token", "id_token" })
        {
            string? value = null;
            var fake = new FakeProvider
            {
                TokenStatus = status,
                TokenEcho = request =>
                {
                    value = echoed switch
                    {
                        "encoded client_secret" => System.Net.WebUtility.UrlEncode(request.Form["client_secret"]),
                        "access_token" or "refresh_token" or "id_token" => $"fake-issued-{echoed}",
                        _ => request.Form[echoed],
                    };
                    var text = $"rejected: {value}.";
                    var body = new Dictionary<string, object> { ["error"] = "invalid_grant" };
                    if (field == "error object")
                    {
                        body["error"] = new { detail = text };
                    }
                    else
                    {
                        body[field] = text;
                    }
                    if (echoed.EndsWith("_token", StringComparison.Ordinal))
                    {
                        body[echoed] = value;
                    }
                    return System.Text.Json.JsonSerializer.Serialize(body);
                },
            };
            using var harness = Create(provider, o =>
            {
                o.UsePkce = true;
                o.ClientSecret = secret;
            }, fake);

            var (_, result) = await harness.SignInAsync(CallbackPath(provider));

            Assert.Null(result.Ticket);
            var data = string.Join(' ', harness.LastFailure!.Data.Values.Cast<object>());
            var everything = $"{harness.Logs.Text} {harness.LastFailure} {data}";
            Assert.DoesNotContain(value!, everything);
            Assert.Contains("[redacted]", everything);
        }
    }

    [Theory]
    [InlineData("Kakao", HttpStatusCode.OK)]
    [InlineData("Kakao", HttpStatusCode.BadRequest)]
    [InlineData("Naver", HttpStatusCode.OK)]
    [InlineData("Naver", HttpStatusCode.BadRequest)]
    public async Task Token_errors_keep_the_standard_failure_data(string provider, HttpStatusCode status)
    {
        using var harness = Create(provider, fake: new FakeProvider
        {
            TokenStatus = status,
            TokenBody = """{"error":"invalid_grant","error_description":"bad code","error_uri":"https://example/e"}""",
        });

        await harness.SignInAsync(CallbackPath(provider));

        Assert.Equal("invalid_grant", harness.LastFailure!.Data["error"]?.ToString());
        Assert.Equal("bad code", harness.LastFailure.Data["error_description"]?.ToString());
        Assert.Equal("https://example/e", harness.LastFailure.Data["error_uri"]?.ToString());
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task A_null_error_member_is_not_a_failure(string provider)
    {
        using var harness = Create(provider, fake: new FakeProvider
        {
            TokenBody = $$"""{"access_token":"{{FakeProvider.AccessToken}}","token_type":"bearer","error":null}""",
        });

        var (_, result) = await harness.SignInAsync(CallbackPath(provider));

        Assert.Equal(HttpStatusCode.OK, result.Status);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Successful_sign_in_does_not_log_the_code_or_verifier(string provider)
    {
        using var harness = Create(provider, o => o.UsePkce = true);

        await harness.SignInAsync(CallbackPath(provider));

        Assert.DoesNotContain(OAuthFlowHarness.AuthorizationCode, harness.Logs.Text);
        Assert.DoesNotContain(harness.Provider.Requests.First().Form["code_verifier"], harness.Logs.Text);
    }

    [Theory]
    [InlineData("Kakao", HttpStatusCode.Unauthorized, """{"msg":"secret-body-marker","code":-401}""")]
    [InlineData("Naver", HttpStatusCode.Unauthorized, """{"resultcode":"024","message":"secret-body-marker"}""")]
    [InlineData("Kakao", HttpStatusCode.OK, "secret-body-marker")]
    [InlineData("Naver", HttpStatusCode.OK, "secret-body-marker")]
    [InlineData("Kakao", HttpStatusCode.OK, "[]")]
    [InlineData("Naver", HttpStatusCode.OK, "[]")]
    [InlineData("Kakao", HttpStatusCode.OK, "{}")]
    [InlineData("Kakao", HttpStatusCode.OK, """{"id":null}""")]
    [InlineData("Kakao", HttpStatusCode.OK, """{"id":""}""")]
    [InlineData("Kakao", HttpStatusCode.OK, """{"id":{"nested":1}}""")]
    [InlineData("Naver", HttpStatusCode.OK, "{}")]
    [InlineData("Naver", HttpStatusCode.OK, """{"resultcode":"024","message":"secret-body-marker","response":{"id":"x"}}""")]
    [InlineData("Naver", HttpStatusCode.OK, """{"resultcode":"00","message":"success"}""")]
    [InlineData("Naver", HttpStatusCode.OK, """{"resultcode":"00","response":null}""")]
    [InlineData("Naver", HttpStatusCode.OK, """{"resultcode":"00","response":{"id":""}}""")]
    [InlineData("Naver", HttpStatusCode.OK, """{"resultcode":0,"response":{"id":"x"}}""")]
    public async Task Profile_failures_do_not_sign_in_and_do_not_log_the_body(string provider, HttpStatusCode status, string body)
    {
        using var harness = Create(provider);
        harness.Provider.UserStatus = status;
        harness.Provider.UserBody = body;

        var (_, result) = await harness.SignInAsync(CallbackPath(provider));

        Assert.Equal(HttpStatusCode.BadRequest, result.Status);
        Assert.Null(result.Ticket);
        Assert.Contains($"{provider} user information", result.Failure);
        Assert.DoesNotContain("secret-body-marker", harness.Logs.Text + result.Failure);
        AssertNoSecrets(harness.Logs.Text + result.Failure);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Opting_in_to_pkce_sends_a_verifier_matching_the_challenge(string provider)
    {
        using var harness = Create(provider, o => o.UsePkce = true);

        var (challenge, result) = await harness.SignInAsync(CallbackPath(provider));

        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal("S256", challenge.Query["code_challenge_method"]);
        var verifier = harness.Provider.Requests.First().Form["code_verifier"];
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(verifier));
        Assert.Equal(challenge.Query["code_challenge"], Microsoft.AspNetCore.WebUtilities.WebEncoders.Base64UrlEncode(hash));
        Assert.DoesNotContain(verifier, challenge.Location.Query);
        Assert.False(result.Ticket!.Properties.Items.ContainsKey("code_verifier"));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Creating_ticket_event_sees_the_profile_and_can_add_claims(string provider)
    {
        using var harness = Create(provider, o => o.Events.OnCreatingTicket = context =>
        {
            context.Identity!.AddClaim(new Claim("seen", context.User.ValueKind.ToString()));
            return Task.CompletedTask;
        });

        var (_, result) = await harness.SignInAsync(CallbackPath(provider));

        Assert.Equal("Object", OAuthFlowHarness.Claim(result, "seen"));
    }

    [Theory]
    [InlineData("Kakao", "token")]
    [InlineData("Kakao", "user")]
    [InlineData("Naver", "token")]
    [InlineData("Naver", "user")]
    public async Task Aborting_the_callback_request_cancels_the_provider_request(string provider, string endpoint)
    {
        using var harness = Create(provider, fake: new FakeProvider { HangOn = endpoint });
        var challenge = await harness.ChallengeAsync();
        using var abort = new CancellationTokenSource();

        var callback = harness.CallbackAsync(CallbackPath(provider),
            new() { ["code"] = "fake-code", ["state"] = challenge.Query["state"] }, challenge.Cookies, abort.Token);
        await harness.Provider.Hanging.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await abort.CancelAsync();

        await harness.Provider.Cancelled.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await Assert.ThrowsAnyAsync<Exception>(() => callback);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Additional_authorization_parameters_are_preserved(string provider)
    {
        using var harness = Create(provider, o => o.AdditionalAuthorizationParameters.Add("extra", "a&b=c"));

        Assert.Equal("a&b=c", (await harness.ChallengeAsync()).Query["extra"]);
    }
}

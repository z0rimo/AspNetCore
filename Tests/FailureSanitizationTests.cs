using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.OAuth;
using Zolab.AspNetCore.Authentication.Kakao.Extensions;
using Zolab.AspNetCore.Authentication.Naver.Extensions;

namespace Zolab.AspNetCore.Authentication.OAuth.Tests;

/// <summary>Nothing a provider writes may reach a failure or a log, in any form.</summary>
public class FailureSanitizationTests
{
    private const string Marker = "provider-text-marker";
    private const string Secret = "fake secret+/=&value";

    public static TheoryData<string> Providers => new() { "Kakao", "Naver" };

    private static string CallbackPath(string provider) => $"/signin-{provider.ToLowerInvariant()}";

    private static OAuthFlowHarness Create(string provider, FakeProvider? fake = null, Action<OAuthOptions>? configure = null)
    {
        fake ??= new FakeProvider();
        fake.UserBody = provider == "Kakao"
            ? """{"id":1}"""
            : """{"resultcode":"00","response":{"id":"x"}}""";
        Action<OAuthOptions> all = o =>
        {
            o.UsePkce = true;
            o.ClientSecret = Secret;
            configure?.Invoke(o);
        };
        return provider == "Kakao"
            ? new OAuthFlowHarness((auth, o) => auth.AddKakao(options => o(options)), provider, all, provider: fake)
            : new OAuthFlowHarness((auth, o) => auth.AddNaver(options => o(options)), provider, all, provider: fake);
    }

    private static string Everything(OAuthFlowHarness harness)
    {
        var failure = harness.LastFailure!;
        var data = string.Join(' ', failure.Data.Keys.Cast<object>().Select(k => $"{k}={failure.Data[k]}"));
        return $"{harness.Logs.Text}\n{failure}\n{data}";
    }

    // Ways of repeating a value that comparing against the original cannot catch.
    private static string[] Transformations(string value) =>
    [
        value,
        value[..(value.Length / 2)],
        value[(value.Length / 2)..],
        Convert.ToBase64String(Encoding.UTF8.GetBytes(value)),
        Convert.ToHexString(Encoding.UTF8.GetBytes(value)),
        new string(value.Reverse().ToArray()),
        string.Join(' ', value.ToCharArray()),
        Uri.EscapeDataString(Uri.EscapeDataString(value)),
    ];

    public static TheoryData<string, string, HttpStatusCode> ErrorFields()
    {
        var data = new TheoryData<string, string, HttpStatusCode>();
        foreach (var provider in new[] { "Kakao", "Naver" })
        {
            foreach (var field in new[] { "error", "error_description", "error_uri", "error_code", "error object" })
            {
                data.Add(provider, field, HttpStatusCode.OK);
                data.Add(provider, field, HttpStatusCode.BadRequest);
            }
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(ErrorFields))]
    public async Task Transformed_secret_echoes_in_token_errors_do_not_leak(string provider, string field, HttpStatusCode status)
    {
        foreach (var source in new[] { "client_secret", "code_verifier" })
        {
            for (var transformation = 0; transformation < Transformations("sample").Length; transformation++)
            {
                var index = transformation;
                string? echoed = null;
                var fake = new FakeProvider
                {
                    TokenStatus = status,
                    TokenEcho = request =>
                    {
                        echoed = Transformations(request.Form[source])[index];
                        var body = new Dictionary<string, object> { ["error"] = "invalid_grant" };
                        body[field == "error object" ? "error" : field] =
                            field == "error object" ? new { detail = echoed } : echoed;
                        return JsonSerializer.Serialize(body);
                    },
                };
                using var harness = Create(provider, fake);

                var (_, result) = await harness.SignInAsync(CallbackPath(provider));

                Assert.Null(result.Ticket);
                Assert.DoesNotContain(echoed!, Everything(harness));
            }
        }
    }

    [Theory]
    [InlineData("Kakao", HttpStatusCode.OK)]
    [InlineData("Kakao", HttpStatusCode.BadRequest)]
    [InlineData("Naver", HttpStatusCode.OK)]
    [InlineData("Naver", HttpStatusCode.BadRequest)]
    public async Task Token_errors_report_a_fixed_message_classification_and_status(string provider, HttpStatusCode status)
    {
        using var harness = Create(provider, new FakeProvider
        {
            TokenStatus = status,
            TokenBody = $$"""{"error":"invalid_grant","error_description":"{{Marker}}","error_uri":"https://example/{{Marker}}","error_code":"{{Marker}}"}""",
        });

        await harness.SignInAsync(CallbackPath(provider));

        var name = provider == "Kakao" ? "Kakao" : "NAVER";
        Assert.Equal($"{name} token endpoint failure: invalid_grant (status {(int)status}).", harness.LastFailure!.Message);
        Assert.Equal("invalid_grant", harness.LastFailure.Data["error"]);
        Assert.Single(harness.LastFailure.Data);
        Assert.DoesNotContain(Marker, Everything(harness));
    }

    [Theory]
    [InlineData("invalid_request", "invalid_request")]
    [InlineData("invalid_client", "invalid_client")]
    [InlineData("invalid_grant", "invalid_grant")]
    [InlineData("unauthorized_client", "unauthorized_client")]
    [InlineData("unsupported_grant_type", "unsupported_grant_type")]
    [InlineData("invalid_scope", "invalid_scope")]
    [InlineData("server_error", "server_error")]
    [InlineData("temporarily_unavailable", "temporarily_unavailable")]
    [InlineData("INVALID_GRANT", "unrecognized_error")]
    [InlineData("invalid_grant " + Marker, "unrecognized_error")]
    [InlineData(Marker, "unrecognized_error")]
    [InlineData("", "unrecognized_error")]
    public async Task Only_allowlisted_error_values_are_reported(string error, string expected)
    {
        foreach (var provider in new[] { "Kakao", "Naver" })
        {
            using var harness = Create(provider, new FakeProvider { TokenBody = JsonSerializer.Serialize(new { error }) });

            await harness.SignInAsync(CallbackPath(provider));

            Assert.Equal(expected, harness.LastFailure!.Data["error"]);
            Assert.DoesNotContain(Marker, Everything(harness));
        }
    }

    [Theory]
    [InlineData("Kakao", "server_error", "server_error")]
    [InlineData("Kakao", "consent_required", "consent_required")]
    [InlineData("Kakao", Marker, "unrecognized_error")]
    [InlineData("Kakao", "access_denied", "access_denied")]
    [InlineData("Naver", "server_error", "server_error")]
    [InlineData("Naver", Marker, "unrecognized_error")]
    [InlineData("Naver", "access_denied", "access_denied")]
    public async Task Callback_errors_are_classified_and_provider_text_is_dropped(string provider, string error, string expected)
    {
        using var harness = Create(provider);
        var challenge = await harness.ChallengeAsync();

        var result = await harness.CallbackAsync(CallbackPath(provider), new()
        {
            ["error"] = error,
            ["error_description"] = Marker,
            ["error_uri"] = $"https://example/{Marker}",
            ["state"] = challenge.Query["state"],
        }, challenge.Cookies);

        Assert.Equal(HttpStatusCode.BadRequest, result.Status);
        Assert.Null(result.Ticket);
        Assert.Empty(harness.Provider.Requests);
        Assert.Equal(expected, harness.LastFailure!.Data["error"]);
        Assert.Single(harness.LastFailure.Data);
        Assert.Contains(expected, harness.LastFailure.Message);
        Assert.DoesNotContain(Marker, Everything(harness));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task An_unusable_charset_header_does_not_leak(string provider)
    {
        foreach (var endpoint in new[] { "token", "user" })
        {
            using var harness = Create(provider, new FakeProvider { BadCharset = (endpoint, Marker) });

            var (_, result) = await harness.SignInAsync(CallbackPath(provider));

            Assert.Null(result.Ticket);
            Assert.DoesNotContain(Marker, Everything(harness));
        }
    }

    // A real socket and the real HTTP stack: its parse errors can quote what the server sent.
    [Theory]
    [InlineData("Kakao", "token", "HTTP/1.1 " + Marker)]
    [InlineData("Naver", "token", "HTTP/1.1 " + Marker)]
    [InlineData("Kakao", "token", "HTTP/1.1 200 OK\r\n" + Marker)]
    [InlineData("Naver", "token", "HTTP/1.1 200 OK\r\n" + Marker)]
    [InlineData("Kakao", "token", "HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\n\r\n" + Marker)]
    [InlineData("Naver", "token", "HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\n\r\n" + Marker)]
    [InlineData("Kakao", "user", "HTTP/1.1 " + Marker)]
    [InlineData("Naver", "user", "HTTP/1.1 " + Marker)]
    [InlineData("Kakao", "user", "HTTP/1.1 200 OK\r\n" + Marker)]
    [InlineData("Naver", "user", "HTTP/1.1 200 OK\r\n" + Marker)]
    public async Task Malformed_HTTP_from_the_provider_does_not_leak(string provider, string endpoint, string response)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var server = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            var stream = client.GetStream();
            _ = await stream.ReadAsync(new byte[16384]);
            await stream.WriteAsync(Encoding.ASCII.GetBytes(response + "\r\n\r\n"));
            client.Client.Shutdown(SocketShutdown.Send);
            await Task.Delay(500);
        });
        var broken = new Uri($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/{endpoint}");
        var fake = new FakeProvider { ForwardToNetwork = broken };
        using var harness = Create(provider, fake, o =>
        {
            if (endpoint == "token")
            {
                o.TokenEndpoint = broken.ToString();
            }
            else
            {
                o.UserInformationEndpoint = broken.ToString();
            }
        });

        var (_, result) = await harness.SignInAsync(CallbackPath(provider));
        await server.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Null(result.Ticket);
        Assert.Contains(endpoint == "token" ? "token endpoint" : "user information", harness.LastFailure!.Message);
        Assert.DoesNotContain(Marker, Everything(harness));
    }
}

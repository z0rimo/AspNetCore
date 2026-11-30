using System.Net;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OAuth;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Zolab.AspNetCore.Authentication.OAuth.Tests;

/// <summary>A request the handler sent to the (fake) provider.</summary>
public sealed record BackchannelRequest(HttpMethod Method, Uri Uri, string? Authorization, string Body)
{
    public Dictionary<string, string> Form =>
        QueryHelpers.ParseQuery(Body).ToDictionary(p => p.Key, p => p.Value.ToString());
}

/// <summary>Stands in for the provider's token and profile endpoints. Never touches the network.</summary>
public sealed class FakeProvider : HttpMessageHandler
{
    public const string AccessToken = "fake-access-token-7f3a";
    public const string RefreshToken = "fake-refresh-token-91bc";
    public const string ClientSecret = "fake-client-secret-55de";

    public List<BackchannelRequest> Requests { get; } = [];

    public HttpStatusCode TokenStatus { get; set; } = HttpStatusCode.OK;

    public string TokenBody { get; set; } =
        $$"""{"access_token":"{{AccessToken}}","refresh_token":"{{RefreshToken}}","token_type":"bearer","expires_in":"3600"}""";

    /// <summary>Builds the token response from the request, so that it can echo what was sent.</summary>
    public Func<BackchannelRequest, string>? TokenEcho { get; set; }

    /// <summary>Makes one endpoint claim an unsupported charset.</summary>
    public (string Endpoint, string Charset)? BadCharset { get; set; }

    /// <summary>Requests to this URI go through the real HTTP stack, to a local test server.</summary>
    public Uri? ForwardToNetwork { get; set; }

    private readonly HttpMessageInvoker _network = new(new SocketsHttpHandler { UseProxy = false });

    public HttpStatusCode UserStatus { get; set; } = HttpStatusCode.OK;

    public string UserBody { get; set; } = "{}";

    /// <summary>"token" or "user": that endpoint never answers until the request is cancelled.</summary>
    public string? HangOn { get; set; }

    public TaskCompletionSource Hanging { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource Cancelled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.RequestUri == ForwardToNetwork)
        {
            return await _network.SendAsync(request, cancellationToken);
        }

        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Add(new(request.Method, request.RequestUri!, request.Headers.Authorization?.ToString(), body));
        var isToken = request.RequestUri!.AbsolutePath.EndsWith("/token", StringComparison.Ordinal);
        if (HangOn == (isToken ? "token" : "user"))
        {
            Hanging.SetResult();
            try
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                Cancelled.SetResult();
                throw;
            }
        }
        var result = new HttpResponseMessage(isToken ? TokenStatus : UserStatus)
        {
            Content = new StringContent(isToken ? TokenEcho?.Invoke(Requests[^1]) ?? TokenBody : UserBody, Encoding.UTF8, "application/json"),
        };
        if (BadCharset?.Endpoint == (isToken ? "token" : "user"))
        {
            result.Content.Headers.ContentType!.CharSet = BadCharset.Value.Charset;
        }
        return result;
    }
}

public sealed class CapturingLoggerProvider : ILoggerProvider
{
    private readonly StringBuilder _text = new();

    public string Text
    {
        get { lock (_text) { return _text.ToString(); } }
    }

    public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

    public void Dispose() { }

    private sealed class Logger(CapturingLoggerProvider owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            // ASP.NET Core's request logging records the callback URL, including the code. That is the host's
            // setting, not something the handlers write, so it is left out of the leak assertions.
            if (category.StartsWith("Microsoft.AspNetCore.Hosting", StringComparison.Ordinal))
            {
                return;
            }
            lock (owner._text) { owner._text.AppendLine(formatter(state, exception)).AppendLine(exception?.ToString()); }
        }
    }
}

public sealed record Challenge(Uri Location, Dictionary<string, string> Query, string Cookies);

public sealed record CallbackResult(HttpStatusCode Status, string? Failure, AuthenticationTicket? Ticket);

/// <summary>Runs a real ASP.NET Core pipeline so that state, correlation cookies and PKCE are the framework's own.</summary>
public sealed class OAuthFlowHarness : IDisposable
{
    private readonly WebApplication _app;
    private readonly TestServer _server;
    private AuthenticationTicket? _ticket;
    private Exception? _failure;

    public Exception? LastFailure => _failure;

    public const string AuthorizationCode = "fake-code";

    public FakeProvider Provider { get; }
    public CapturingLoggerProvider Logs { get; } = new();

    public OAuthFlowHarness(Action<AuthenticationBuilder, Action<OAuthOptions>> addScheme, string scheme,
        Action<OAuthOptions>? configure = null, Action<AuthenticationProperties>? challenge = null,
        Func<AuthenticationProperties>? createProperties = null, FakeProvider? provider = null)
    {
        Provider = provider ?? new FakeProvider();
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        builder.WebHost.UseTestServer();
        builder.Logging.AddProvider(Logs).SetMinimumLevel(LogLevel.Trace);
        var services = builder.Services;
        var auth = services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie();
        addScheme(auth, options =>
        {
            options.ClientId = "fake-client-id";
            options.ClientSecret = FakeProvider.ClientSecret;
            options.BackchannelHttpHandler = Provider;
                options.BackchannelTimeout = TimeSpan.FromMinutes(5);
            options.Events.OnTicketReceived = context =>
            {
                _ticket = new AuthenticationTicket(context.Principal!, context.Properties, context.Scheme.Name);
                context.Response.StatusCode = StatusCodes.Status200OK;
                context.HandleResponse();
                return Task.CompletedTask;
            };
            options.Events.OnRemoteFailure = context =>
            {
                _failure = context.Failure;
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                context.HandleResponse();
                return Task.CompletedTask;
            };
            configure?.Invoke(options);
        });

        _app = builder.Build();
        var app = _app;
        app.UseAuthentication();
        app.Run(async context =>
        {
            var properties = createProperties?.Invoke() ?? new AuthenticationProperties();
            properties.RedirectUri = "/done";
            challenge?.Invoke(properties);
            await context.ChallengeAsync(scheme, properties);
        });
        _app.Start();
        _server = _app.GetTestServer();
        _server.BaseAddress = new Uri("https://app.example/");
    }

    public async Task<Challenge> ChallengeAsync()
    {
        using var response = await _server.CreateClient().GetAsync("/login");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location!;
        var cookies = string.Join("; ", response.Headers.GetValues("Set-Cookie").Select(c => c.Split(';')[0]));
        return new Challenge(location, QueryHelpers.ParseQuery(location.Query).ToDictionary(p => p.Key, p => p.Value.ToString()), cookies);
    }

    public async Task<CallbackResult> CallbackAsync(string callbackPath, Dictionary<string, string?> query, string? cookies,
        CancellationToken cancellationToken = default)
    {
        _ticket = null;
        _failure = null;
        using var request = new HttpRequestMessage(HttpMethod.Get, QueryHelpers.AddQueryString(callbackPath, query));
        if (cookies is not null)
        {
            request.Headers.Add("Cookie", cookies);
        }
        using var response = await _server.CreateClient().SendAsync(request, cancellationToken);
        return new CallbackResult(response.StatusCode, _failure?.Message, _ticket);
    }

    /// <summary>Challenge followed by a successful provider redirect back to the application.</summary>
    public async Task<(Challenge Challenge, CallbackResult Result)> SignInAsync(string callbackPath)
    {
        var challenge = await ChallengeAsync();
        var result = await CallbackAsync(callbackPath,
            new() { ["code"] = AuthorizationCode, ["state"] = challenge.Query["state"] }, challenge.Cookies);
        return (challenge, result);
    }

    public static string? Claim(CallbackResult result, string type) => result.Ticket?.Principal.FindFirst(type)?.Value;

    public static string[] Claims(CallbackResult result, string type) =>
        result.Ticket!.Principal.FindAll(type).Select(c => c.Value).ToArray();

    public void Dispose() => ((IDisposable)_app).Dispose();
}

using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using LiveCheck;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OAuth;
using Zolab.AspNetCore.Authentication.Kakao.Extensions;
using Zolab.AspNetCore.Authentication.Naver.Extensions;

var builder = WebApplication.CreateBuilder(args);

// Loaded in every environment, so that credentials never need to be in a file in the repository.
builder.Configuration.AddUserSecrets<Program>(optional: true);
// Environment variables and the command line still win.
builder.Configuration.AddEnvironmentVariables();
builder.Configuration.AddCommandLine(args);

// The framework's request logging prints callback URLs, which carry the authorization code.
builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);

var url = builder.Configuration["urls"] ?? "http://localhost:5080";
const string loopbackOnly = "This tool listens on one loopback address only.";
if (!Uri.TryCreate(url, UriKind.Absolute, out var parsed) ||
    !(parsed.Host == "localhost" || (IPAddress.TryParse(parsed.Host.Trim('[', ']'), out var ip) && IPAddress.IsLoopback(ip))) ||
    builder.Configuration.GetSection("Kestrel:Endpoints").GetChildren().Any())
{
    throw new InvalidOperationException(loopbackOnly);
}
// The normalised form: Kestrel would bind every interface for a host name it does not recognise.
builder.WebHost.UseUrls(parsed.GetLeftPart(UriPartial.Authority));

var mode = builder.Configuration["LiveCheck:Pkce"] ?? "normal";
if (mode is not ("normal" or "wrong" or "omit"))
{
    throw new InvalidOperationException("LiveCheck:Pkce must be normal, wrong or omit.");
}
var probe = new PkceProbe(mode);
// Random per run: lets two sign-ins be compared without showing the identifier.
var fingerprintKey = RandomNumberGenerator.GetBytes(32);
// The session cookie outlives a restart; results are shown only for sign-ins made by this process.
var run = Guid.NewGuid().ToString("N");

var authentication = builder.Services
    .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie();

void Common(OAuthOptions options, string provider)
{
    options.ClientId = builder.Configuration[$"Authentication:{provider}:ClientId"]!;
    options.ClientSecret = builder.Configuration[$"Authentication:{provider}:ClientSecret"]!;
    options.BackchannelHttpHandler = probe;
    options.Events.OnCreatingTicket = context =>
    {
        context.Identity!.AddClaim(new Claim("livecheck:provider", provider));
        context.Identity.AddClaim(new Claim("livecheck:run", run));
        if (provider == "Kakao" && context.User.TryGetProperty("kakao_account", out var account) &&
            account.ValueKind == JsonValueKind.Object)
        {
            foreach (var flag in new[] { "is_email_valid", "is_email_verified", "email_needs_agreement" })
            {
                if (account.TryGetProperty(flag, out var value))
                {
                    context.Identity.AddClaim(new Claim($"livecheck:{flag}", value.ValueKind.ToString()));
                }
            }
        }
        return Task.CompletedTask;
    };
    options.Events.OnRemoteFailure = context =>
    {
        // The library's failure messages are fixed text, a classification and a status code.
        context.Response.Redirect("/failed?reason=" + Uri.EscapeDataString(context.Failure?.Message ?? "unknown"));
        context.HandleResponse();
        return Task.CompletedTask;
    };
}

var configured = new[] { "Kakao", "Naver" }
    .Where(p => !string.IsNullOrEmpty(builder.Configuration[$"Authentication:{p}:ClientId"]) &&
                !string.IsNullOrEmpty(builder.Configuration[$"Authentication:{p}:ClientSecret"]))
    .ToArray();

if (configured.Contains("Kakao"))
{
    authentication.AddKakao(options =>
    {
        Common(options, "Kakao");
        foreach (var scope in (builder.Configuration["Authentication:Kakao:Scopes"] ?? "")
                     .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            options.Scope.Add(scope);
        }
    });
}
if (configured.Contains("Naver"))
{
    authentication.AddNaver(options =>
    {
        Common(options, "Naver");
        // Off by default in the package; NAVER does not document PKCE for these endpoints.
        options.UsePkce = builder.Configuration.GetValue("Authentication:Naver:UsePkce", false);
    });
}

var app = builder.Build();
app.UseAuthentication();

static IResult Page(string body) => Results.Content(
    $"<!doctype html><meta charset=utf-8><title>LiveCheck</title><body style=\"font-family:sans-serif;margin:2rem\">{body}<p><a href=\"/\">Home</a>",
    "text/html; charset=utf-8");

app.MapGet("/", () => Page(
    $"<h1>LiveCheck</h1><p>PKCE mode: <b>{mode}</b></p>" +
    (configured.Length == 0
        ? "<p>No provider is configured. See docs/live-verification.md.</p>"
        : string.Concat(configured.Select(p => $"<p><a href=\"/login/{p}\">Sign in with {p}</a></p>")))));

app.MapGet("/login/{provider}", async (string provider, HttpContext context) =>
{
    if (!configured.Contains(provider))
    {
        return Results.NotFound();
    }

    probe.Reset();
    await context.SignOutAsync();
    return Results.Challenge(new AuthenticationProperties { RedirectUri = "/result" }, [provider]);
});

// Shows facts about the claims, never their values.
app.MapGet("/result", (HttpContext context) =>
{
    var user = context.User;
    var provider = user.FindFirstValue("livecheck:provider");
    if (provider is null || user.FindFirstValue("livecheck:run") != run)
    {
        return Page("<h1>Not signed in</h1>");
    }

    var id = user.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";
    var rows = new List<(string, string)>
    {
        ("Provider", provider),
        ("PKCE mode", mode),
        ("Token exchange", probe.Last(provider == "Kakao" ? "kauth.kakao.com" : "nid.naver.com") ?? "not observed"),
        ("NameIdentifier present", (id.Length > 0).ToString()),
        ("NameIdentifier length", id.Length.ToString()),
        ("NameIdentifier all digits", (id.Length > 0 && id.All(char.IsAsciiDigit)).ToString()),
        ("NameIdentifier fingerprint (this run only)",
            Convert.ToHexString(HMACSHA256.HashData(fingerprintKey, Encoding.UTF8.GetBytes(provider + ":" + id)))[..12]),
        ("Name claim present", user.HasClaim(c => c.Type == ClaimTypes.Name).ToString()),
        ("Email claim count", user.FindAll(ClaimTypes.Email).Count().ToString()),
    };
    rows.AddRange(user.Claims.Where(c => c.Type.StartsWith("livecheck:is_", StringComparison.Ordinal) ||
                                         c.Type == "livecheck:email_needs_agreement")
        .Select(c => (c.Type["livecheck:".Length..], c.Value)));

    var table = string.Concat(rows.Select(r =>
        $"<tr><td>{HtmlEncoder.Default.Encode(r.Item1)}</td><td><b>{HtmlEncoder.Default.Encode(r.Item2)}</b></td></tr>"));
    return Page($"<h1>Signed in</h1><table>{table}</table><p><a href=\"/logout\">Clear local session</a></p>");
});

app.MapGet("/failed", (string reason) => Page(
    $"<h1>Sign-in failed</h1><p>PKCE mode: <b>{mode}</b></p><p>{HtmlEncoder.Default.Encode(reason)}</p>" +
    $"<p>Kakao token exchange: {HtmlEncoder.Default.Encode(probe.Last("kauth.kakao.com") ?? "none")}</p>" +
    $"<p>NAVER token exchange: {HtmlEncoder.Default.Encode(probe.Last("nid.naver.com") ?? "none")}</p>"));

app.MapGet("/logout", async (HttpContext context) =>
{
    await context.SignOutAsync();
    return Results.Redirect("/");
});

app.Logger.LogInformation("Configured providers: {Providers}. PKCE mode: {Mode}.",
    configured.Length == 0 ? "none" : string.Join(", ", configured), mode);
await app.StartAsync();

// Checked again against what was actually bound.
if (app.Urls.Any(bound => !Uri.TryCreate(bound, UriKind.Absolute, out var address) || !address.IsLoopback))
{
    await app.StopAsync();
    throw new InvalidOperationException(loopbackOnly);
}

await app.WaitForShutdownAsync();

public partial class Program;

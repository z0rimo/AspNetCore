using System.Collections.Concurrent;
using Microsoft.AspNetCore.WebUtilities;

namespace LiveCheck;

/// <summary>
/// Sits between the handler and the provider's token endpoint. It can damage or drop the PKCE verifier for the
/// negative tests, and records only whether a verifier was sent and the HTTP status. Never bodies or values.
/// </summary>
public sealed class PkceProbe(string mode) : DelegatingHandler(new SocketsHttpHandler())
{
    private readonly ConcurrentDictionary<string, string> _last = new();

    public string? Last(string host) => _last.GetValueOrDefault(host);

    /// <summary>Called when a new attempt starts, so that no earlier result can be mistaken for its own.</summary>
    public void Reset() => _last.Clear();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.Method != HttpMethod.Post || request.Content is null)
        {
            return await base.SendAsync(request, cancellationToken);
        }

        var form = QueryHelpers.ParseQuery(await request.Content.ReadAsStringAsync(cancellationToken))
            .ToDictionary(pair => pair.Key, pair => pair.Value.ToString());
        var verifier = "not sent by the handler";
        if (form.TryGetValue("code_verifier", out var original))
        {
            verifier = "sent unchanged";
            if (mode == "wrong")
            {
                // Same length and alphabet, different value.
                form["code_verifier"] = new string(original.Select(c => c == 'A' ? 'B' : 'A').ToArray());
                verifier = "replaced with a wrong value";
            }
            else if (mode == "omit")
            {
                form.Remove("code_verifier");
                verifier = "removed";
            }
            request.Content = new FormUrlEncodedContent(form);
        }

        var response = await base.SendAsync(request, cancellationToken);
        _last[request.RequestUri!.Host] = $"code_verifier {verifier}; token endpoint status {(int)response.StatusCode}";
        return response;
    }
}

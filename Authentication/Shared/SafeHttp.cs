namespace Zolab.AspNetCore.Authentication.Internal;

/// <summary>
/// HTTP calls whose failures do not quote the provider. The HTTP stack's own parse errors can include the bytes
/// it received, so only the error category is kept.
/// </summary>
internal static class SafeHttp
{
    public static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpRequestMessage request,
        string description, CancellationToken cancellationToken)
    {
        try
        {
            return await client.SendAsync(request, cancellationToken);
        }
        catch (HttpRequestException exception)
        {
            throw new HttpRequestException(exception.HttpRequestError,
                $"{description} request failed ({exception.HttpRequestError}).", null, exception.StatusCode);
        }
    }

    public static async Task<string> ReadAsync(HttpResponseMessage response, string description,
        CancellationToken cancellationToken)
    {
        try
        {
            return await response.Content.ReadAsStringAsync(cancellationToken);
        }
        // An unsupported charset is reported with the header's value in the message.
        catch (Exception exception) when (exception is InvalidOperationException or IOException or HttpRequestException)
        {
            throw new HttpRequestException($"{description} response could not be read.");
        }
    }
}

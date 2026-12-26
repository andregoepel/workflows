using System.Net;

namespace AndreGoepel.Workflows.Producer;

/// <summary>Sends single GET requests with a response limit and deadline; redirects are returned, never followed.</summary>
internal sealed class BoundedHttp(HttpClient client)
{
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(30);

    internal static HttpClient CreateClient() =>
        new(
            new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                AutomaticDecompression = DecompressionMethods.None,
                UseCookies = false,
                UseProxy = false,
            }
        )
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };

    internal async Task<HttpReply> GetAsync(
        Uri address,
        IReadOnlyDictionary<string, string> headers,
        CancellationToken cancellationToken
    )
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(Deadline);
        using var request = new HttpRequestMessage(HttpMethod.Get, address);
        request.Headers.UserAgent.ParseAdd("workflows-producer/1.0");
        foreach (var (name, value) in headers)
            request.Headers.TryAddWithoutValidation(name, value);
        using var response = await client.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            deadline.Token
        );
        return new(
            (int)response.StatusCode,
            response.Headers.ToDictionary(
                header => header.Key,
                header => string.Join(", ", header.Value),
                StringComparer.OrdinalIgnoreCase
            ),
            await ReadBodyAsync(response, deadline.Token)
        );
    }

    private static async Task<byte[]> ReadBodyAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken
    )
    {
        await using var body = await response.Content.ReadAsStreamAsync(cancellationToken);
        return await BoundedStream.ReadAsync(
            body,
            StrictJson.ResponseLimit,
            "HTTP response exceeds limit",
            cancellationToken
        );
    }
}

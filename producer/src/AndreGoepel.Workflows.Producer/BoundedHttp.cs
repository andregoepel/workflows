using System.Net;

namespace AndreGoepel.Workflows.Producer;

/// <summary>Sends single requests with a response limit and deadline; redirects are returned, never followed.</summary>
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

    internal Task<HttpReply> GetAsync(
        Uri address,
        IReadOnlyDictionary<string, string> headers,
        CancellationToken cancellationToken
    ) => SendAsync(HttpMethod.Get, address, headers, null, cancellationToken);

    internal async Task<HttpReply> PutAsync(
        Uri address,
        IReadOnlyDictionary<string, string> headers,
        string mediaType,
        byte[] body,
        CancellationToken cancellationToken
    )
    {
        using var content = new ByteArrayContent(body);
        content.Headers.ContentType = new(mediaType);
        return await SendAsync(HttpMethod.Put, address, headers, content, cancellationToken);
    }

    private async Task<HttpReply> SendAsync(
        HttpMethod method,
        Uri address,
        IReadOnlyDictionary<string, string> headers,
        HttpContent? content,
        CancellationToken cancellationToken
    )
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(Deadline);
        using var request = new HttpRequestMessage(method, address) { Content = content };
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

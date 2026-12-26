using System.Net;

namespace AndreGoepel.Workflows.Producer.Tests;

internal sealed class StubHandler(
    params (int Status, (string Name, string Value)[] Headers, byte[] Body)[] replies
) : HttpMessageHandler
{
    private readonly Queue<(
        int Status,
        (string Name, string Value)[] Headers,
        byte[] Body
    )> _replies = new(replies);

    internal List<(string Address, string? Authorization)> Requests { get; } = [];
    internal List<(string Address, string? MediaType, byte[] Body)> Uploads { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken
    )
    {
        Requests.Add((request.RequestUri!.AbsoluteUri, request.Headers.Authorization?.ToString()));
        if (request.Method == HttpMethod.Put)
            Uploads.Add(
                (
                    request.RequestUri.AbsoluteUri,
                    request.Content!.Headers.ContentType?.ToString(),
                    await request.Content.ReadAsByteArrayAsync(cancellationToken)
                )
            );
        var (status, headers, body) = _replies.Dequeue();
        var response = new HttpResponseMessage((HttpStatusCode)status)
        {
            Content = new ByteArrayContent(body),
        };
        foreach (var (name, value) in headers)
            response.Headers.TryAddWithoutValidation(name, value);
        return response;
    }
}

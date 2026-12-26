using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace AndreGoepel.Workflows.Producer.Tests;

/// <summary>Serves GitHub, artifact storage and GHCR over the real HTTP adapters without a network.</summary>
internal sealed class HostedServices(FakeGitHub github) : HttpMessageHandler
{
    private const string Api = "https://api.github.com/repos/example-org/atlas";
    private const string Storage = "https://results.blob.core.windows.net/archive?sig=signed";

    internal static readonly byte[] Manifest =
        """{"schemaVersion":2,"mediaType":"application/vnd.oci.image.manifest.v1+json"}"""u8.ToArray();

    internal static readonly string Digest =
        "sha256:" + Convert.ToHexStringLower(SHA256.HashData(Manifest));

    internal bool Published { get; set; }
    internal bool RegistryUnreachable { get; set; }

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken
    )
    {
        var address = request.RequestUri!.AbsoluteUri;
        if (address == Storage)
            return Reply(HttpStatusCode.OK, github.Archive);
        if (address.EndsWith("/actions/artifacts/6001/zip", StringComparison.Ordinal))
            return Reply(HttpStatusCode.Redirect, [], ("Location", Storage));
        if (address.StartsWith(Api, StringComparison.Ordinal))
            return Reply(HttpStatusCode.OK, github.Respond(address[Api.Length..]));
        if (RegistryUnreachable)
            throw new HttpRequestException("secret-address");
        if (address.StartsWith("https://ghcr.io/token?", StringComparison.Ordinal))
            return Reply(HttpStatusCode.OK, """{"token":"pull"}"""u8.ToArray());
        Assert.StartsWith("https://ghcr.io/v2/example-org/atlas/manifests/", address);
        return Published
            ? Reply(HttpStatusCode.OK, Manifest, ("Docker-Content-Digest", Digest))
            : Reply(
                HttpStatusCode.NotFound,
                Encoding.UTF8.GetBytes("""{"errors":[{"code":"MANIFEST_UNKNOWN"}]}""")
            );
    }

    private static Task<HttpResponseMessage> Reply(
        HttpStatusCode status,
        byte[] body,
        params (string Name, string Value)[] headers
    )
    {
        var response = new HttpResponseMessage(status) { Content = new ByteArrayContent(body) };
        foreach (var (name, value) in headers)
            response.Headers.TryAddWithoutValidation(name, value);
        return Task.FromResult(response);
    }
}

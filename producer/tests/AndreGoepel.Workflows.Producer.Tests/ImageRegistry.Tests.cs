using System.Security.Cryptography;
using System.Text;

namespace AndreGoepel.Workflows.Producer.Tests;

public sealed class ImageRegistryTests
{
    private const string Manifest =
        """{"schemaVersion":2,"mediaType":"application/vnd.oci.image.manifest.v1+json"}""";

    private static readonly string Tag = "verified-v2-" + TestData.Commit;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("MANIFEST_UNKNOWN")]
    [InlineData("NAME_UNKNOWN")]
    public async Task FindDigest_ExplicitAbsence_ReturnsNull(string code)
    {
        // Arrange
        using var handler = Reply(404, $$"""{"errors":[{"code":"{{code}}"}]}""");

        // Act
        var digest = await Registry(handler).FindDigestAsync(Tag, Token);

        // Assert
        Assert.Null(digest);
        Assert.Equal(
            [
                (
                    "https://ghcr.io/token?service=ghcr.io&scope=repository%3Aexample-org%2Fatlas%3Apull",
                    "Basic " + Convert.ToBase64String("actor:secret"u8)
                ),
                ($"https://ghcr.io/v2/example-org/atlas/manifests/{Tag}", "Bearer pull"),
            ],
            handler.Requests
        );
    }

    [Theory]
    [InlineData(401, "denied")]
    [InlineData(403, "denied")]
    [InlineData(429, "slow")]
    [InlineData(500, "failed")]
    [InlineData(302, "")]
    [InlineData(404, """{"errors":[{"code":"DENIED"}]}""")]
    [InlineData(404, """{"errors":[{"code":"MANIFEST_UNKNOWN"},{"code":"DENIED"}]}""")]
    [InlineData(404, """{"errors":[]}""")]
    [InlineData(404, "{}")]
    [InlineData(404, "not found")]
    public async Task FindDigest_UnconfirmedAbsence_Refuses(int status, string body)
    {
        // Arrange
        using var handler = Reply(status, body);

        // Act / Assert
        await Assert.ThrowsAsync<ProducerRefusal>(() =>
            Registry(handler).FindDigestAsync(Tag, Token)
        );
    }

    [Theory]
    [InlineData(401, """{"token":"pull"}""")]
    [InlineData(200, "{}")]
    [InlineData(200, """{"token":""}""")]
    [InlineData(200, """{"token":"a\r\nX-Injected: 1"}""")]
    public async Task FindDigest_InvalidAuthentication_SendsNoLookup(int status, string body)
    {
        // Arrange
        using var handler = new StubHandler((status, [], Encoding.UTF8.GetBytes(body)));

        // Act / Assert
        await Assert.ThrowsAsync<ProducerRefusal>(() =>
            Registry(handler).FindDigestAsync(Tag, Token)
        );
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task FindDigest_ImageManifest_ComputesDigestFromBytes()
    {
        // Arrange
        var expected = Digest(Manifest);
        using var handler = Reply(200, Manifest, expected);

        // Act
        var digest = await Registry(handler).FindDigestAsync(expected, Token);

        // Assert
        Assert.Equal(expected, digest);
    }

    [Theory]
    [InlineData("header", "Registry manifest digest mismatch")]
    [InlineData("no header", "Registry manifest digest mismatch")]
    [InlineData("reference", "Registry returned another digest")]
    [InlineData("index", "Expected one image manifest, not an index")]
    [InlineData("nested index", "Expected one image manifest, not an index")]
    [InlineData("schema", "Expected one image manifest, not an index")]
    public async Task FindDigest_UnexpectedManifest_Refuses(string change, string refusal)
    {
        // Arrange
        var manifest = change switch
        {
            "index" =>
                """{"schemaVersion":2,"mediaType":"application/vnd.oci.image.index.v1+json","manifests":[]}""",
            "nested index" => Manifest[..^1] + ",\"manifests\":[]}",
            "schema" => Manifest.Replace("2,", "1,", StringComparison.Ordinal),
            _ => Manifest,
        };
        var header = change switch
        {
            "header" => TestData.Digest,
            "no header" => null,
            _ => Digest(manifest),
        };
        using var handler = Reply(200, manifest, header);

        // Act
        var error = await Assert.ThrowsAsync<ProducerRefusal>(() =>
            Registry(handler).FindDigestAsync(change == "reference" ? TestData.Digest : Tag, Token)
        );

        // Assert
        Assert.Equal(refusal, error.Message);
    }

    private static string Digest(string manifest) =>
        "sha256:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(manifest)));

    private static StubHandler Reply(int status, string body, string? digest = null) =>
        new(
            (200, [], """{"token":"pull"}"""u8.ToArray()),
            (
                status,
                digest is null ? [] : [("Docker-Content-Digest", digest)],
                Encoding.UTF8.GetBytes(body)
            )
        );

    private static ImageRegistry Registry(StubHandler handler) =>
        new(new(new(handler)), TestData.Configuration.Image, "actor", "secret");
}

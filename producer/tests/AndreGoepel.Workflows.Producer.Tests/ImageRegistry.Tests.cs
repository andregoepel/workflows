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

    [Fact]
    public async Task Associate_AbsentTag_UploadsExactManifestBytes()
    {
        // Arrange
        using var handler = Replies(Found(), Missing(), (201, Digest(Manifest), ""), Found());

        // Act
        await Registry(handler).AssociateAsync("v1.2.3", Digest(Manifest), Token);

        // Assert
        var upload = Assert.Single(handler.Uploads);
        Assert.Equal("https://ghcr.io/v2/example-org/atlas/manifests/v1.2.3", upload.Address);
        Assert.Equal("application/vnd.oci.image.manifest.v1+json", upload.MediaType);
        Assert.Equal(Encoding.UTF8.GetBytes(Manifest), upload.Body);
        Assert.Equal(
            ["pull", "pull", "pull%2Cpush", "pull"],
            handler
                .Requests.Where(request => request.Address.Contains("/token?"))
                .Select(request => request.Address.Split("%3A")[^1])
        );
    }

    [Fact]
    public async Task Associate_TagWithSameDigest_UploadsNothing()
    {
        // Arrange
        using var handler = Replies(Found(), Found());

        // Act
        await Registry(handler).AssociateAsync("v1.2.3", Digest(Manifest), Token);

        // Assert
        Assert.Empty(handler.Uploads);
    }

    [Theory]
    [InlineData("missing source", "Source image missing")]
    [InlineData("other digest", "Release image tag already differs")]
    [InlineData("unknown tag state", "Registry lookup failed (status 403); refusing rebuild")]
    public async Task Associate_UnprovenState_UploadsNothing(string state, string refusal)
    {
        // Arrange
        using var handler = state switch
        {
            "missing source" => Replies(Missing()),
            "other digest" => Replies(Found(), Found(Manifest + " ")),
            _ => Replies(Found(), (403, null, "denied")),
        };

        // Act
        var error = await Assert.ThrowsAsync<ProducerRefusal>(() =>
            Registry(handler).AssociateAsync("v1.2.3", Digest(Manifest), Token)
        );

        // Assert
        Assert.Equal(refusal, error.Message);
        Assert.Empty(handler.Uploads);
    }

    [Theory]
    [InlineData(200)]
    [InlineData(202)]
    [InlineData(307)]
    [InlineData(401)]
    [InlineData(403)]
    [InlineData(429)]
    [InlineData(500)]
    [InlineData(201, true)]
    public async Task Associate_UnconfirmedUpload_IsNotRepeated(
        int status,
        bool otherDigest = false
    )
    {
        // Arrange
        var digest = otherDigest ? TestData.Digest : Digest(Manifest);
        using var handler = Replies(Found(), Missing(), (status, digest, ""));

        // Act
        var error = await Assert.ThrowsAsync<ProducerRefusal>(() =>
            Registry(handler).AssociateAsync("v1.2.3", Digest(Manifest), Token)
        );

        // Assert
        Assert.Equal("Registry did not confirm the exact release digest", error.Message);
        Assert.Single(handler.Uploads);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Associate_ReadbackAbsentOrChanged_Refuses(bool absent)
    {
        // Arrange
        using var handler = Replies(
            Found(),
            Missing(),
            (201, Digest(Manifest), ""),
            absent ? Missing() : Found(Manifest + " ")
        );

        // Act
        var error = await Assert.ThrowsAsync<ProducerRefusal>(() =>
            Registry(handler).AssociateAsync("v1.2.3", Digest(Manifest), Token)
        );

        // Assert
        Assert.Equal("Release image tag changed after copy", error.Message);
    }

    private static (int Status, string? Digest, string Body) Found(string manifest = Manifest) =>
        (200, Digest(manifest), manifest);

    private static (int Status, string? Digest, string Body) Missing() =>
        (404, null, """{"errors":[{"code":"MANIFEST_UNKNOWN"}]}""");

    private static string Digest(string manifest) =>
        "sha256:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(manifest)));

    private static StubHandler Reply(int status, string body, string? digest = null) =>
        Replies((status, digest, body));

    private static StubHandler Replies(
        params (int Status, string? Digest, string Body)[] replies
    ) =>
        new([
            .. replies.SelectMany(reply =>
                new (int, (string, string)[], byte[])[]
                {
                    (200, [], """{"token":"pull"}"""u8.ToArray()),
                    (
                        reply.Status,
                        reply.Digest is null ? [] : [("Docker-Content-Digest", reply.Digest)],
                        Encoding.UTF8.GetBytes(reply.Body)
                    ),
                }
            ),
        ]);

    private static ImageRegistry Registry(StubHandler handler) =>
        new(new(new(handler)), TestData.Configuration.Image, "actor", "secret");
}

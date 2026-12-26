namespace AndreGoepel.Workflows.Producer.Tests;

public sealed class GitHubApiTests
{
    private const string Storage =
        "https://results.blob.core.windows.net/artifact?signature=test%2Bvalue";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task DownloadArtifact_ApprovedRedirect_ReceivesNoCredentials()
    {
        // Arrange
        using var handler = new StubHandler(
            (302, [("Location", Storage)], []),
            (200, [], "archive"u8.ToArray())
        );

        // Act
        var archive = await Api(handler).DownloadArtifactAsync(6001, Token);

        // Assert
        Assert.Equal("archive"u8.ToArray(), archive);
        Assert.Equal(
            [
                (
                    "https://api.github.com/repos/example-org/atlas/actions/artifacts/6001/zip",
                    "Bearer secret"
                ),
                (Storage, null),
            ],
            handler.Requests
        );
    }

    [Theory]
    [InlineData("http://results.blob.core.windows.net/a")]
    [InlineData("https://evil.example/a")]
    [InlineData("https://results.blob.core.windows.net.evil.example/a")]
    [InlineData("https://user:secret@results.blob.core.windows.net/a")]
    [InlineData("https://results.blob.core.windows.net:444/a")]
    [InlineData("https://results.blob.core.windows.net/a#fragment")]
    [InlineData("/a")]
    [InlineData(null)]
    public async Task DownloadArtifact_UnapprovedRedirect_IsNotRequested(string? location)
    {
        // Arrange
        using var handler = new StubHandler(
            (302, location is null ? [] : [("Location", location)], [])
        );

        // Act / Assert
        await Assert.ThrowsAsync<ProducerRefusal>(() =>
            Api(handler).DownloadArtifactAsync(6001, Token)
        );
        Assert.Single(handler.Requests);
    }

    [Theory]
    [InlineData(200, GitHubApi.ArchiveLimit, true)]
    [InlineData(200, GitHubApi.ArchiveLimit + 1, false)]
    [InlineData(403, 1, false)]
    [InlineData(302, 1, false)]
    public async Task DownloadArtifact_StorageReply_IsBounded(int status, int length, bool accepted)
    {
        // Arrange
        using var handler = new StubHandler(
            (302, [("Location", Storage)], []),
            (status, [], new byte[length])
        );

        // Act
        var error = await Record.ExceptionAsync(() =>
            Api(handler).DownloadArtifactAsync(6001, Token)
        );

        // Assert
        Assert.Equal(accepted, error is null);
    }

    [Fact]
    public async Task Read_LargerOrMissingRateLimit_NeverRestoresAllowance()
    {
        // Arrange
        using var handler = new StubHandler(
            (200, [("x-ratelimit-remaining", "200")], "{}"u8.ToArray()),
            (200, [("x-ratelimit-remaining", "300")], "{}"u8.ToArray()),
            (200, [], "{}"u8.ToArray())
        );
        var api = Api(handler);
        var observed = new List<int>();

        // Act
        for (var index = 0; index < 3; index++)
        {
            await api.ReadAsync("", Token);
            observed.Add(api.Remaining);
        }

        // Assert
        Assert.Equal([200, 199, 198], observed);
    }

    [Fact]
    public async Task Read_ExhaustedAllowance_SendsNoFurtherRequest()
    {
        // Arrange
        using var handler = new StubHandler(
            (403, [("x-ratelimit-remaining", "0")], "{}"u8.ToArray())
        );
        var api = Api(handler);

        // Act
        var first = await Assert.ThrowsAsync<ProducerRefusal>(() => api.ReadAsync("", Token));
        var second = await Assert.ThrowsAsync<ProducerRefusal>(() => api.ReadAsync("", Token));

        // Assert
        Assert.Equal("GitHub request failed (status 403)", first.Message);
        Assert.Equal("GitHub API budget exhausted", second.Message);
        Assert.Single(handler.Requests);
    }

    private static GitHubApi Api(StubHandler handler) =>
        new(new(new(handler)), "example-org/atlas", "secret");
}

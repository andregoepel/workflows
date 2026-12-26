using System.Text.Json.Nodes;

namespace AndreGoepel.Workflows.Producer.Tests;

public sealed class HostedReleaseTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("producer-").FullName;
    private readonly FakeRelease _github = new();
    private readonly JsonObject _event;
    private readonly Dictionary<string, string?> _environment;

    public HostedReleaseTests()
    {
        _event = TestData.ReleaseEvent(_github);
        _environment = TestData.ReleaseEnvironment(Path.Combine(_root, "event.json"));
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task Read_PublishedRelease_ReturnsConfigurationAndRelease()
    {
        // Act
        var (configuration, release) = await ReadAsync();

        // Assert
        Assert.Equal(TestData.Commit, configuration.Commit);
        Assert.Equal(TestData.Configuration.Repository, configuration.Repository);
        Assert.Equal(_github.Published, release);
    }

    [Theory]
    [InlineData("GITHUB_EVENT_NAME", "push")]
    [InlineData("GITHUB_EVENT_NAME", "workflow_dispatch")]
    [InlineData("GITHUB_REF", "refs/heads/main")]
    [InlineData("GITHUB_REF", "refs/tags/v1.2.4")]
    [InlineData("GITHUB_SERVER_URL", "https://github.example")]
    [InlineData("RUNNER_ENVIRONMENT", "self-hosted")]
    [InlineData("GITHUB_REPOSITORY_ID", "1002")]
    [InlineData("GITHUB_REPOSITORY", "fork/atlas")]
    [InlineData("GITHUB_SHA", "main")]
    [InlineData("GITHUB_EVENT_PATH", null)]
    [InlineData("INPUT_IMAGE", "ghcr.io/other/atlas")]
    public async Task Read_ForeignCaller_Refuses(string name, string? value)
    {
        // Arrange
        _environment[name] = value;

        // Act / Assert
        await Assert.ThrowsAsync<ProducerRefusal>(ReadAsync);
    }

    [Theory]
    [InlineData("edited")]
    [InlineData("created")]
    [InlineData("foreign repository")]
    [InlineData("draft")]
    [InlineData("oversized")]
    public async Task Read_OtherEvent_Refuses(string change)
    {
        // Arrange
        switch (change)
        {
            case "foreign repository":
                _event["repository"]!["id"] = 1002;
                break;
            case "draft":
                _event["release"]!["draft"] = true;
                break;
            case "oversized":
                _event["padding"] = new string('x', StrictJson.ResponseLimit);
                break;
            default:
                _event["action"] = change;
                break;
        }

        // Act / Assert
        await Assert.ThrowsAsync<ProducerRefusal>(ReadAsync);
    }

    private async Task<HostedRelease> ReadAsync()
    {
        await File.WriteAllTextAsync(
            Path.Combine(_root, "event.json"),
            _event.ToJsonString(),
            TestContext.Current.CancellationToken
        );
        return await HostedRelease.ReadAsync(
            _environment.GetValueOrDefault,
            TestContext.Current.CancellationToken
        );
    }
}

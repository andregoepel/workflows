namespace AndreGoepel.Workflows.Producer.Tests;

public sealed class ArtifactRetentionCommandTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("producer-").FullName;
    private readonly FakeRetention _github = new();
    private readonly StringWriter _output = new();
    private readonly StringWriter _errors = new();

    public void Dispose()
    {
        _github.Dispose();
        _output.Dispose();
        _errors.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public async Task Run_OriginalAndRerun_ConfirmRetainedArtifact()
    {
        // Arrange
        var (first, repeated) = (OutputPath("first.json"), OutputPath("repeated.json"));
        Assert.Equal(
            0,
            await RunAsync("observe", "123", "1", TestData.Commit, first, "--completed")
        );
        _github.Run["run_attempt"] = 2;
        Assert.Equal(
            0,
            await RunAsync("observe", "123", "2", TestData.Commit, repeated, "--completed")
        );
        await DelayObservationAsync(repeated);

        // Act
        var exitCode = await RunAsync("compare", first, repeated);

        // Assert
        Assert.Equal("", _errors.ToString());
        Assert.Equal(0, exitCode);
        Assert.Contains("\"artifact_retained\": true", _output.ToString());
        Assert.Contains("\"deployment_evidence\": false", _output.ToString());
        Assert.All(_github.Requests, request => Assert.StartsWith("GET ", request));
    }

    [Fact]
    public async Task Observe_MissingArtifact_IsRecordedBeforeRefusal()
    {
        // Arrange
        _github.Artifacts.Clear();
        var path = OutputPath("missing.json");

        // Act
        var exitCode = await RunAsync("observe", "123", "1", TestData.Commit, path);

        // Assert
        Assert.Equal(1, exitCode);
        Assert.Contains("Expected one retained diagnostic artifact", _errors.ToString());
        Assert.Empty(RetentionSnapshot.Read(await ReadAsync(path)).Artifacts);
        Assert.Contains("\"artifacts\": []", _output.ToString());
    }

    [Fact]
    public async Task Observe_ExistingObservation_IsNeverReplaced()
    {
        // Arrange
        var path = OutputPath("earlier.json");
        await File.WriteAllTextAsync(path, "earlier", TestContext.Current.CancellationToken);

        // Act
        var exitCode = await RunAsync("observe", "123", "1", TestData.Commit, path);

        // Assert
        Assert.Equal(1, exitCode);
        Assert.StartsWith("::error::Retention diagnosis refused.", _errors.ToString());
        Assert.Equal("earlier"u8.ToArray(), await ReadAsync(path));
    }

    [Theory]
    [InlineData(null, 0)]
    [InlineData("--completed", 1)]
    public async Task Observe_RunningAttempt_NeedsNoCompletionUnlessRequested(
        string? option,
        int expected
    )
    {
        // Arrange
        _github.Run["status"] = "in_progress";
        _github.Run["conclusion"] = null;
        string[] arguments = ["observe", "123", "1", TestData.Commit, OutputPath("running.json")];

        // Act
        var exitCode = await RunAsync(option is null ? arguments : [.. arguments, option]);

        // Assert
        Assert.Equal(expected, exitCode);
    }

    [Fact]
    public async Task Preflight_IdleRepository_ReportsNoDispatch()
    {
        // Act
        var exitCode = await RunAsync("preflight", TestData.Commit);

        // Assert
        Assert.Equal(0, exitCode);
        Assert.Contains("\"dispatch_performed\": false", _output.ToString());
        Assert.All(_github.Requests, request => Assert.StartsWith("GET ", request));
    }

    private string OutputPath(string name) => Path.Combine(_root, name);

    private static Task<byte[]> ReadAsync(string path) =>
        File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken);

    private static async Task DelayObservationAsync(string path) =>
        await File.WriteAllBytesAsync(
            path,
            (
                RetentionSnapshot.Read(await ReadAsync(path)) with
                {
                    ObservedAt = "2026-12-26T00:01:00Z",
                }
            ).Write(),
            TestContext.Current.CancellationToken
        );

    private async Task<int> RunAsync(params string[] arguments)
    {
        using var client = new HttpClient(_github, disposeHandler: false);
        return await ProducerCommand.RunAsync(
            ["artifact-retention", .. arguments],
            new(
                name => name == "GH_TOKEN" ? "secret-token" : null,
                client,
                new FakeCommands(),
                new SimulatedTime()
            ),
            _output,
            _errors,
            TestContext.Current.CancellationToken
        );
    }
}

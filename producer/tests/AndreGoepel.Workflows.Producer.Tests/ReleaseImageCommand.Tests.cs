using System.Text.Json.Nodes;

namespace AndreGoepel.Workflows.Producer.Tests;

public sealed class ReleaseImageCommandTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("producer-").FullName;
    private readonly FakeRelease _github = new("v2.0.0-rc.1+build.001", HostedServices.Digest);
    private readonly HostedServices _services;
    private readonly FakeCommands _commands = new();
    private readonly Dictionary<string, string?> _environment;
    private readonly StringWriter _output = new();
    private readonly StringWriter _errors = new();

    public ReleaseImageCommandTests()
    {
        _services = new(_github.Respond, () => _github.GitHub.Archive);
        _services.PublishCommit();
        _commands.Inspection = new JsonArray(
            FakeCommands.Image(TestData.Build, HostedServices.Digest)
        );
        var published = Path.Combine(_root, "event.json");
        File.WriteAllText(published, TestData.ReleaseEvent(_github).ToJsonString());
        _environment = TestData.ReleaseEnvironment(published);
        _environment["GITHUB_REF"] = "refs/tags/v2.0.0-rc.1+build.001";
        _environment["GH_TOKEN"] = "secret-token";
        _environment["GITHUB_ACTOR"] = "actor";
        _environment["RUNNER_TEMP"] = _root;
        _environment["GITHUB_OUTPUT"] = Path.Combine(_root, "outputs");
        _environment["GITHUB_STEP_SUMMARY"] = Path.Combine(_root, "summary");
    }

    private string RecordPath =>
        Path.Combine(_root, "release-association-v1", ReleaseAssociation.DocumentName);

    public void Dispose()
    {
        _services.Dispose();
        _output.Dispose();
        _errors.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public async Task Run_PublishedRelease_CopiesExactManifestAndWritesOutputs()
    {
        // Act
        var exitCode = await RunAsync();

        // Assert
        var image = $"{TestData.Configuration.Image}@{HostedServices.Digest}";
        Assert.Equal("", _errors.ToString());
        Assert.Equal(0, exitCode);
        Assert.Equal(["v2.0.0-rc.1_build.001"], _services.Copies);
        Assert.Equal(
            $"image={image}\ndigest={HostedServices.Digest}\nrelease-tag=v2.0.0-rc.1_build.001\n",
            await ReadAsync(_environment["GITHUB_OUTPUT"]!)
        );
        Assert.Equal(
            $"Release `v2.0.0-rc.1+build.001` → `{image}`\n",
            await ReadAsync(_environment["GITHUB_STEP_SUMMARY"]!)
        );
        Assert.Contains($"\"reference\": \"{image}\"", await ReadAsync(RecordPath));
        Assert.Equal(
            [$"docker pull --platform linux/amd64 {image}", $"docker image inspect {image}"],
            _commands.Calls
        );
    }

    [Fact]
    public async Task Run_RetryAfterCopy_WritesSameRecordWithoutSecondCopy()
    {
        // Arrange
        Assert.Equal(0, await RunAsync());
        var first = await ReadAsync(RecordPath);
        Directory.Delete(Path.GetDirectoryName(RecordPath)!, recursive: true);

        // Act
        var exitCode = await RunAsync();

        // Assert
        Assert.Equal(0, exitCode);
        Assert.Equal(first, await ReadAsync(RecordPath));
        Assert.Single(_services.Copies);
    }

    [Fact]
    public async Task Run_UnreachableRegistry_CopiesNothingAndPrintsNoDetails()
    {
        // Arrange
        _services.RegistryUnreachable = true;

        // Act
        var exitCode = await RunAsync();

        // Assert
        Assert.Equal(1, exitCode);
        Assert.StartsWith("::error::Release association refused.", _errors.ToString());
        Assert.DoesNotContain("secret", _errors.ToString() + _output, StringComparison.Ordinal);
        Assert.Empty(_services.Copies);
        Assert.False(Path.Exists(_environment["GITHUB_OUTPUT"]!));
    }

    private static Task<string> ReadAsync(string path) =>
        File.ReadAllTextAsync(path, TestContext.Current.CancellationToken);

    private async Task<int> RunAsync()
    {
        using var client = new HttpClient(_services, disposeHandler: false);
        return await ProducerCommand.RunAsync(
            ["release-image"],
            new(_environment.GetValueOrDefault, client, _commands, new SimulatedTime()),
            _output,
            _errors,
            TestContext.Current.CancellationToken
        );
    }
}

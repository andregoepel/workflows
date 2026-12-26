using System.Text.Json.Nodes;

namespace AndreGoepel.Workflows.Producer.Tests;

public sealed class ProducerCommandTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("producer-").FullName;
    private readonly FakeGitHub _github = new();
    private readonly HostedServices _services;
    private readonly FakeCommands _commands = new();
    private readonly Dictionary<string, string?> _environment = TestData.Environment();
    private readonly StringWriter _output = new();
    private readonly StringWriter _errors = new();

    public ProducerCommandTests()
    {
        _services = new(_github.Respond, () => _github.Archive);
        _environment["GH_TOKEN"] = "secret-token";
        _environment["GITHUB_ACTOR"] = "actor";
        _environment["GITHUB_WORKSPACE"] = _root;
        _environment["RUNNER_TEMP"] = _root;
        _environment["GITHUB_OUTPUT"] = Path.Combine(_root, "outputs");
        File.WriteAllText(_environment["GITHUB_OUTPUT"]!, "earlier=1\n");
        Directory.CreateDirectory(Path.Combine(_root, "source"));
        File.WriteAllText(Path.Combine(_root, "source", "Dockerfile"), "FROM scratch\n");
        _commands.Inspection = new JsonArray(
            FakeCommands.Image(TestData.Build, HostedServices.Digest)
        );
        _commands.Executed = call =>
        {
            if (call.StartsWith("docker push ", StringComparison.Ordinal))
                _services.PublishCommit();
        };
    }

    private string ManifestPath =>
        Path.Combine(_root, "deployment-manifest-v2", DeploymentManifest.FileName);

    public void Dispose()
    {
        _services.Dispose();
        _output.Dispose();
        _errors.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public async Task Run_FreshCommit_PublishesOnceAndWritesOutputs()
    {
        // Act
        var exitCode = await RunAsync("main-image");

        // Assert
        var image = $"{TestData.Configuration.Image}@{HostedServices.Digest}";
        var target = $"{TestData.Configuration.Image}:verified-v2-{TestData.Commit}";
        Assert.Equal("", _errors.ToString());
        Assert.Equal(0, exitCode);
        Assert.Equal(
            $"earlier=1\ndigest={HostedServices.Digest}\nimage={image}\n",
            await ReadAsync(_environment["GITHUB_OUTPUT"]!)
        );
        Assert.Contains($"\"reference\": \"{image}\"", await ReadAsync(ManifestPath));
        Assert.Equal(
            [
                "git rev-parse HEAD",
                "docker buildx build",
                $"docker image inspect {target}",
                $"docker push {target}",
                $"docker pull --platform linux/amd64 {image}",
                $"docker image inspect {image}",
            ],
            _commands.Calls.Select(call =>
                call.StartsWith("docker buildx build ", StringComparison.Ordinal)
                    ? "docker buildx build"
                    : call
            )
        );
    }

    [Fact]
    public async Task Run_RerunAfterSuccess_ReusesImageAndWritesNewAttempt()
    {
        // Arrange
        Assert.Equal(0, await RunAsync("main-image"));
        _github.RetainManifest(
            await File.ReadAllBytesAsync(ManifestPath, TestContext.Current.CancellationToken)
        );
        _github.Artifacts[0]["workflow_run"]!["id"] = 5002;
        _github.Attempts[5002] = FakeGitHub.Run(TestData.Configuration.Build, TestData.Build);
        _github.Build["run_attempt"] = 2;
        _environment["GITHUB_RUN_ATTEMPT"] = "2";
        Directory.Delete(Path.GetDirectoryName(ManifestPath)!, recursive: true);
        _commands.Calls.Clear();

        // Act
        var exitCode = await RunAsync("main-image");

        // Assert
        Assert.Equal("", _errors.ToString());
        Assert.Equal(0, exitCode);
        Assert.DoesNotContain(_commands.Calls, call =>
            call.Contains("buildx") || call.Contains("push")
        );
        Assert.Contains("\"attempt\": 2,\n    \"number\": 42", await ReadAsync(ManifestPath));
    }

    [Fact]
    public async Task Run_OrphanOfFailedAttempt_IsNeitherReusedNorReplaced()
    {
        // Arrange
        _services.PublishCommit();
        _github.Attempts[5002] = FakeGitHub.Run(
            TestData.Configuration.Build,
            TestData.Build,
            conclusion: "failure"
        );
        _github.Build["run_attempt"] = 2;
        _environment["GITHUB_RUN_ATTEMPT"] = "2";

        // Act
        var exitCode = await RunAsync("main-image");

        // Assert
        Assert.Equal(1, exitCode);
        Assert.Equal("::error::Run did not succeed\n", Lines(_errors));
        Assert.DoesNotContain(_commands.Calls, call =>
            call.Contains("buildx") || call.Contains("push")
        );
        Assert.False(Path.Exists(ManifestPath));
    }

    [Fact]
    public async Task Run_UnreachableRegistry_NeitherBuildsNorPrintsDetails()
    {
        // Arrange
        _services.RegistryUnreachable = true;

        // Act
        var exitCode = await RunAsync("main-image");

        // Assert
        Assert.Equal(1, exitCode);
        Assert.StartsWith("::error::Verified build refused.", _errors.ToString());
        Assert.DoesNotContain("secret", _errors.ToString() + _output, StringComparison.Ordinal);
        Assert.Equal(["git rev-parse HEAD"], _commands.Calls);
    }

    [Fact]
    public async Task Run_OtherCheckout_StopsBeforeAnyRequest()
    {
        // Arrange
        _commands.Head = new string('c', 40) + "\n";

        // Act
        var exitCode = await RunAsync("main-image");

        // Assert
        Assert.Equal(1, exitCode);
        Assert.Equal("::error::Checkout SHA mismatch\n", Lines(_errors));
        Assert.Empty(_github.Calls);
    }

    [Theory]
    [InlineData("atlas", 0)]
    [InlineData("Atlas", 1)]
    public async Task Run_CheckInputs_NeedsNeitherCredentialsNorServices(string app, int expected)
    {
        // Arrange
        _environment["INPUT_APP_ID"] = app;
        _environment.Remove("GH_TOKEN");
        _environment.Remove("GITHUB_EVENT_NAME");

        // Act
        var exitCode = await RunAsync("check-inputs");

        // Assert
        Assert.Equal(expected, exitCode);
        Assert.Equal(expected == 0 ? "" : "::error::Invalid identity\n", Lines(_errors));
        Assert.Empty(_github.Calls);
        Assert.Empty(_commands.Calls);
    }

    [Theory]
    [InlineData]
    [InlineData("release")]
    [InlineData("release-image", "--force")]
    [InlineData("main-image", "--force")]
    [InlineData("check-inputs", "--force")]
    [InlineData("artifact-retention")]
    [InlineData("artifact-retention", "preflight")]
    [InlineData("artifact-retention", "observe", "38", "1", "sha")]
    [InlineData("artifact-retention", "observe", "38", "1", "sha", "out", "--force")]
    [InlineData("artifact-retention", "compare", "first")]
    [InlineData("artifact-retention", "dispatch")]
    public async Task Run_OtherArguments_Refuses(params string[] arguments)
    {
        // Act
        var exitCode = await RunAsync(arguments);

        // Assert
        Assert.Equal(1, exitCode);
        Assert.Empty(_commands.Calls);
    }

    private static string Lines(StringWriter writer) =>
        writer.ToString().Replace("\r\n", "\n", StringComparison.Ordinal);

    private static Task<string> ReadAsync(string path) =>
        File.ReadAllTextAsync(path, TestContext.Current.CancellationToken);

    private async Task<int> RunAsync(params string[] arguments)
    {
        using var client = new HttpClient(_services, disposeHandler: false);
        return await ProducerCommand.RunAsync(
            arguments,
            new(_environment.GetValueOrDefault, client, _commands, new SimulatedTime()),
            _output,
            _errors,
            TestContext.Current.CancellationToken
        );
    }
}

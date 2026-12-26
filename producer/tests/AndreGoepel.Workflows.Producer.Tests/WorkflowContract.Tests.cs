using System.Diagnostics;
using System.Text.RegularExpressions;
using YamlDotNet.RepresentationModel;

namespace AndreGoepel.Workflows.Producer.Tests;

public sealed partial class WorkflowContractTests
{
    private const string MainImage = "verified-main-image.yml";
    private const string ReleaseImage = "verified-release-image.yml";
    private const string Probe = "artifact-retention-probe.yml";
    private const string Program =
        "producer/src/AndreGoepel.Workflows.Producer/bin/Release/net11.0/AndreGoepel.Workflows.Producer.dll";

    [GeneratedRegex(@"\A[A-Za-z0-9_.-]+(?:/[A-Za-z0-9_.-]+)+@[0-9a-f]{40}\z")]
    private static partial Regex PinnedAction { get; }

    public static TheoryData<string> AllWorkflows => [.. WorkflowFile.Names];

    [Theory]
    [MemberData(nameof(AllWorkflows))]
    public void Workflow_ExternalAction_IsPinnedToCommit(string file)
    {
        // Act
        var actions = WorkflowFile
            .Load(file)
            .AllNodes.OfType<YamlMappingNode>()
            .Select(node => node.Value("uses"))
            .OfType<string>()
            .Where(action => !action.StartsWith("./", StringComparison.Ordinal));

        // Assert
        Assert.All(actions, action => Assert.Matches(PinnedAction, action));
    }

    [Theory]
    [InlineData(MainImage)]
    [InlineData(ReleaseImage)]
    [InlineData(Probe)]
    public void Workflow_ActiveEntryPoint_ContainsNoPython(string file)
    {
        // Act / Assert
        Assert.DoesNotContain(
            "python",
            WorkflowFile.Text(file),
            StringComparison.OrdinalIgnoreCase
        );
    }

    [Theory]
    [InlineData(MainImage, "digest", "image")]
    [InlineData(ReleaseImage, "digest", "image", "release-tag")]
    public void Producer_CallerInterface_StaysCompatible(string file, params string[] outputs)
    {
        // Arrange
        string[] required =
        [
            "app-id",
            "build-workflow-id",
            "build-workflow-path",
            "dockerfile",
            "gates",
            "image",
            "source-repository",
            "source-repository-id",
        ];

        // Act
        var triggers = Assert.IsType<YamlMappingNode>(WorkflowFile.Load(file).Find("on"));
        var call = triggers.Find("workflow_call")!;
        var inputs = Assert.IsType<YamlMappingNode>(call.Find("inputs")).Children;

        // Assert
        Assert.Single(triggers.Children);
        Assert.Equal(
            [.. required.Append("context").Order(StringComparer.Ordinal)],
            inputs.Keys.Select(key => key.ToString()).Order(StringComparer.Ordinal)
        );
        Assert.All(inputs.Values, input => Assert.Equal("string", input.Value("type")));
        Assert.All(required, name => Assert.Equal("true", inputs[name].Value("required")));
        Assert.Null(inputs["context"].Value("required"));
        Assert.Equal(".", inputs["context"].Value("default"));
        Assert.Equal(outputs, call.Pairs("outputs").Keys.Order(StringComparer.Ordinal));
        Assert.Null(call.Find("secrets"));
    }

    [Theory]
    [InlineData(MainImage, "github.event_name == 'push' && github.ref == 'refs/heads/main'")]
    [InlineData(
        ReleaseImage,
        "github.event_name == 'release' && github.event.action == 'published'"
    )]
    public void Producer_Job_RunsOnlyForItsEventWithLeastPermissions(string file, string condition)
    {
        // Act
        var workflow = WorkflowFile.Load(file);
        var job = workflow.OnlyJob();

        // Assert
        Assert.Equal(condition, job.Value("if"));
        Assert.Equal("ubuntu-24.04", job.Value("runs-on"));
        Assert.Empty(Assert.IsType<YamlMappingNode>(workflow.Find("permissions")).Children);
        Assert.Equal(
            new Dictionary<string, string?>
            {
                ["contents"] = "read",
                ["actions"] = "read",
                ["packages"] = "write",
            },
            job.Pairs("permissions")
        );
        Assert.Equal("false", job.Find("concurrency")!.Value("cancel-in-progress"));
    }

    [Theory]
    [InlineData(MainImage)]
    [InlineData(ReleaseImage)]
    public void Producer_Source_IsResolvedBeforeFirstCheckout(string file)
    {
        // Act
        var steps = WorkflowFile.Load(file).Steps();
        var checkouts = steps.Where(step => Uses(step, "actions/checkout")).ToArray();

        // Assert
        Assert.Equal("producer-source", steps[0].Value("id"));
        Assert.Equal(
            new Dictionary<string, string?>
            {
                ["repository"] = "andregoepel/workflows",
                ["ref"] = "${{ steps.producer-source.outputs.sha }}",
                ["path"] = "producer",
                ["persist-credentials"] = "false",
            },
            checkouts[0].Pairs("with")
        );
        Assert.All(checkouts, checkout =>
            Assert.Equal("false", checkout.Pairs("with")["persist-credentials"])
        );
    }

    [Theory]
    [InlineData("andregoepel/workflows", "0123456789abcdef0123456789abcdef01234567", true)]
    [InlineData("andregoepel/workflows", "", false)]
    [InlineData("andregoepel/workflows", "main", false)]
    [InlineData("andregoepel/workflows", "0123456789ABCDEF0123456789ABCDEF01234567", false)]
    [InlineData("andregoepel/workflows", "0123456789abcdef0123456789abcdef01234567\nsha=x", false)]
    [InlineData("andregoepel/workflows-fork", "0123456789abcdef0123456789abcdef01234567", false)]
    [InlineData("example-org/atlas", "0123456789abcdef0123456789abcdef01234567", false)]
    [InlineData("", "0123456789abcdef0123456789abcdef01234567", false)]
    public async Task Producer_IdentityScript_AcceptsOnlyThisRepositoryAtCommit(
        string repository,
        string revision,
        bool accepted
    )
    {
        Assert.SkipUnless(
            OperatingSystem.IsLinux(),
            "The script runs in the shell of the hosted runner."
        );

        foreach (var file in new[] { MainImage, ReleaseImage })
        {
            // Arrange
            var step = WorkflowFile.Load(file).Steps()[0];
            Assert.Equal(["WORKFLOW_REPOSITORY", "WORKFLOW_REVISION"], step.Pairs("env").Keys);
            var output = Path.GetTempFileName();

            // Act
            var exitCode = await RunShellAsync(
                step.Value("run")!,
                new()
                {
                    ["WORKFLOW_REPOSITORY"] = repository,
                    ["WORKFLOW_REVISION"] = revision,
                    ["GITHUB_OUTPUT"] = output,
                }
            );
            var written = await File.ReadAllTextAsync(
                output,
                TestContext.Current.CancellationToken
            );
            File.Delete(output);

            // Assert
            Assert.Equal(accepted, exitCode == 0);
            Assert.Equal(accepted ? $"sha={revision}\n" : "", written);
        }
    }

    [Theory]
    [InlineData(MainImage, "main-image")]
    [InlineData(ReleaseImage, "release-image")]
    public void Producer_Command_ReceivesEveryInputOnce(string file, string command)
    {
        // Arrange
        var workflow = WorkflowFile.Load(file);
        var expected = workflow
            .Find("on")!
            .Find("workflow_call")!
            .Pairs("inputs")
            .Keys.ToDictionary(
                name => "INPUT_" + name.Replace('-', '_').ToUpperInvariant(),
                name => (string?)$"${{{{ inputs.{name} }}}}"
            );
        expected["GH_TOKEN"] = "${{ secrets.GITHUB_TOKEN }}";

        // Act
        var step = Assert.Single(workflow.Steps(), step => step.Value("id") == "produce");

        // Assert
        Assert.Equal(expected, step.Pairs("env"));
        Assert.Equal(
            $"dotnet \"$GITHUB_WORKSPACE/producer/{Program}\" {command}",
            step.Value("run")
        );
    }

    [Theory]
    [InlineData(MainImage)]
    [InlineData(ReleaseImage)]
    public void Producer_Credentials_ReachOnlyLoginAndCommand(string file)
    {
        // Act
        var steps = WorkflowFile.Load(file).Steps();
        var build = Assert.Single(steps, step => IsBuild(step, "producer/"));
        var login = Assert.Single(steps, step => Uses(step, "docker/login-action"));
        var privileged = steps.Where(step =>
            step.AllNodes.OfType<YamlScalarNode>()
                .Any(node =>
                    node.Value!.Contains("secrets.", StringComparison.Ordinal)
                    || node.Value.Contains("github.token", StringComparison.Ordinal)
                )
        );

        // Assert
        Assert.Equal([login, steps.Single(step => step.Value("id") == "produce")], privileged);
        Assert.True(IndexOf(steps, build) < IndexOf(steps, login));
        Assert.Null(build.Find("env"));
    }

    [Fact]
    public void MainImage_Artifact_ReplacesOnlyItsOwnManifest()
    {
        // Act
        var upload = WorkflowFile.Load(MainImage).Steps()[^1];

        // Assert
        Assert.True(Uses(upload, "actions/upload-artifact"));
        Assert.Equal(
            new Dictionary<string, string?>
            {
                ["name"] = ReuseEvidence.ArtifactName,
                ["path"] =
                    $"${{{{ runner.temp }}}}/{ReuseEvidence.ArtifactName}/{DeploymentManifest.FileName}",
                ["if-no-files-found"] = "error",
                ["retention-days"] = "90",
                ["compression-level"] = "0",
                ["overwrite"] = "true",
            },
            upload.Pairs("with")
        );
    }

    [Fact]
    public void ReleaseImage_Artifact_IsKeptForEveryAttempt()
    {
        // Act
        var upload = WorkflowFile.Load(ReleaseImage).Steps()[^1];

        // Assert
        Assert.True(Uses(upload, "actions/upload-artifact"));
        Assert.Equal(
            new Dictionary<string, string?>
            {
                ["name"] =
                    $"{ReleaseImageCommand.OutputName}-${{{{ github.run_id }}}}-${{{{ github.run_attempt }}}}",
                ["path"] = $"${{{{ runner.temp }}}}/{ReleaseImageCommand.OutputName}/",
                ["if-no-files-found"] = "error",
                ["retention-days"] = "90",
                ["compression-level"] = "0",
                ["overwrite"] = "false",
            },
            upload.Pairs("with")
        );
    }

    [Fact]
    public void Probe_Rerun_NeverUploadsBeforeObservation()
    {
        // Act
        var workflow = WorkflowFile.Load(Probe);
        var steps = workflow.Steps();
        var upload = Assert.Single(steps, step => Uses(step, "actions/upload-artifact"));
        var observation = steps[^1];

        // Assert
        Assert.Equal(["workflow_dispatch"], workflow.Pairs("on").Keys);
        Assert.Equal(
            new Dictionary<string, string?> { ["contents"] = "read", ["actions"] = "read" },
            workflow.Pairs("permissions")
        );
        Assert.Single(steps, step => IsBuild(step, ""));
        Assert.Equal("github.run_attempt == 1", upload.Value("if"));
        Assert.Equal("false", upload.Pairs("with")["overwrite"]);
        Assert.Equal(RetentionSnapshot.ArtifactName, upload.Pairs("with")["name"]);
        Assert.Null(observation.Value("if"));
        Assert.Contains(
            $"dotnet {Program} artifact-retention observe \"$GITHUB_RUN_ID\" \"$GITHUB_RUN_ATTEMPT\" \"$GITHUB_SHA\" ",
            Whitespace.Replace(observation.Value("run")!, " ")
        );
    }

    [GeneratedRegex(@"[\\\s]+")]
    private static partial Regex Whitespace { get; }

    private static bool Uses(YamlNode step, string action) =>
        step.Value("uses")?.StartsWith(action + "@", StringComparison.Ordinal) == true;

    private static bool IsBuild(YamlNode step, string checkout) =>
        step.Value("run") == "dotnet build -c Release -p:RestoreLockedMode=true"
        && step.Value("working-directory")
            == checkout + "producer/src/AndreGoepel.Workflows.Producer";

    private static int IndexOf(IReadOnlyList<YamlNode> steps, YamlNode step) =>
        steps.ToList().FindIndex(candidate => ReferenceEquals(candidate, step));

    private static async Task<int> RunShellAsync(
        string script,
        Dictionary<string, string> environment
    )
    {
        var start = new ProcessStartInfo("/bin/bash") { RedirectStandardError = true };
        start.ArgumentList.Add("-e");
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add(script);
        foreach (var (name, value) in environment)
            start.Environment[name] = value;
        using var process = Process.Start(start)!;
        await process.WaitForExitAsync(TestContext.Current.CancellationToken);
        return process.ExitCode;
    }
}

using System.Diagnostics;
using System.Text;

namespace AndreGoepel.Workflows.Producer.Tests;

public sealed class CommandRunnerTests
{
    private static readonly string Shell = OperatingSystem.IsWindows() ? "cmd" : "sh";
    private static readonly string Option = OperatingSystem.IsWindows() ? "/c" : "-c";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Capture_RealChild_ReceivesOnlyAllowlistedEnvironment()
    {
        // Arrange
        var secrets = new Dictionary<string, string?>
        {
            ["GH_TOKEN"] = "secret-gh",
            ["GITHUB_TOKEN"] = "secret-github",
            ["ACTIONS_RUNTIME_TOKEN"] = "secret-runtime",
            ["ACTIONS_ID_TOKEN_REQUEST_TOKEN"] = "secret-id",
            ["INPUT_GATES"] = "secret-input",
            ["DOCKER_CONFIG"] = "visible-config",
        };
        foreach (var (name, value) in secrets)
            Environment.SetEnvironmentVariable(name, value);

        // Act
        string output;
        try
        {
            output = await CaptureAsync(OperatingSystem.IsWindows() ? "set" : "env");
        }
        finally
        {
            foreach (var name in secrets.Keys)
                Environment.SetEnvironmentVariable(name, null);
        }

        // Assert
        Assert.Contains("DOCKER_CONFIG=visible-config", output, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-", output, StringComparison.Ordinal);
        Assert.DoesNotContain("TOKEN", output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Run_FailingChild_Refuses()
    {
        // Act
        var refusal = await Assert.ThrowsAsync<ProducerRefusal>(() =>
            Runner().RunAsync(Shell, [Option, "exit 3"], null, Token)
        );

        // Assert
        Assert.Equal("A required command failed", refusal.Message);
    }

    [Fact]
    public async Task Execute_ChildBeyondLimit_IsStopped()
    {
        // Arrange
        var command = OperatingSystem.IsWindows() ? "ping -n 60 127.0.0.1" : "sleep 60";
        var elapsed = Stopwatch.StartNew();

        // Act
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Runner()
                .ExecuteAsync(
                    Shell,
                    [Option, command],
                    null,
                    capture: true,
                    TimeSpan.FromMilliseconds(500),
                    Token
                )
        );

        // Assert
        Assert.True(elapsed.Elapsed < TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task Capture_CommandOnlyInCurrentDirectoryOrRelativePath_IsNotFound()
    {
        // Arrange
        var name = "planted-" + Guid.NewGuid().ToString("N");
        var file = OperatingSystem.IsWindows() ? name + ".exe" : name;
        await File.WriteAllTextAsync(file, "#!/bin/sh\necho planted\n", Token);
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        var runner = new CommandRunner(variable =>
            variable == "PATH" ? $".{Path.PathSeparator}{Path.PathSeparator}bin" : null
        );

        // Act
        ProducerRefusal refusal;
        try
        {
            refusal = await Assert.ThrowsAsync<ProducerRefusal>(() =>
                runner.CaptureAsync(name, [], null, Token)
            );
        }
        finally
        {
            File.Delete(file);
        }

        // Assert
        Assert.Equal("A required command is not installed", refusal.Message);
    }

    private static CommandRunner Runner() => new(Environment.GetEnvironmentVariable);

    private static async Task<string> CaptureAsync(string command) =>
        Encoding.UTF8.GetString(await Runner().CaptureAsync(Shell, [Option, command], null, Token));
}

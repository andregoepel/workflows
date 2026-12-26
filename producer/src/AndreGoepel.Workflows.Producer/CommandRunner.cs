using System.Diagnostics;

namespace AndreGoepel.Workflows.Producer;

/// <summary>Runs tools from absolute PATH entries with an allowlisted environment that contains no GitHub token.</summary>
internal sealed class CommandRunner(Func<string, string?> environment) : ICommandRunner
{
    private static readonly TimeSpan RunLimit = TimeSpan.FromMinutes(40);
    private static readonly TimeSpan CaptureLimit = TimeSpan.FromMinutes(2);

    private static readonly string[] Inherited =
    [
        "PATH",
        "HOME",
        "DOCKER_CONFIG",
        "DOCKER_HOST",
        "DOCKER_CERT_PATH",
        "DOCKER_TLS_VERIFY",
        "BUILDX_BUILDER",
        "LANG",
        // Docker Desktop needs these for local validation on Windows.
        "SYSTEMROOT",
        "PROGRAMFILES",
        "PROGRAMDATA",
        "USERPROFILE",
        "LOCALAPPDATA",
        "APPDATA",
    ];

    public Task RunAsync(
        string command,
        IReadOnlyList<string> arguments,
        string? directory,
        CancellationToken cancellationToken
    ) => ExecuteAsync(command, arguments, directory, capture: false, RunLimit, cancellationToken);

    public Task<byte[]> CaptureAsync(
        string command,
        IReadOnlyList<string> arguments,
        string? directory,
        CancellationToken cancellationToken
    ) =>
        ExecuteAsync(command, arguments, directory, capture: true, CaptureLimit, cancellationToken);

    internal async Task<byte[]> ExecuteAsync(
        string command,
        IReadOnlyList<string> arguments,
        string? directory,
        bool capture,
        TimeSpan limit,
        CancellationToken cancellationToken
    )
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(limit);
        using var process = new Process
        {
            StartInfo = CreateStartInfo(command, arguments, directory, capture),
        };
        process.Start();
        try
        {
            process.StandardInput.Close();
            var output = capture ? await ReadOutputAsync(process, deadline.Token) : [];
            await process.WaitForExitAsync(deadline.Token);
            ProducerRefusal.Unless(process.ExitCode == 0, "A required command failed");
            return output;
        }
        finally
        {
            await StopAsync(process);
        }
    }

    private ProcessStartInfo CreateStartInfo(
        string command,
        IReadOnlyList<string> arguments,
        string? directory,
        bool capture
    )
    {
        var start = new ProcessStartInfo(FindExecutable(command), arguments)
        {
            WorkingDirectory = directory ?? "",
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = capture,
            RedirectStandardError = capture,
        };
        start.Environment.Clear();
        foreach (var name in Inherited)
            if (environment(name) is { } value)
                start.Environment[name] = value;
        return start;
    }

    // Process.Start would search the current directory before PATH.
    private string FindExecutable(string command)
    {
        var file = OperatingSystem.IsWindows() ? command + ".exe" : command;
        return (environment("PATH") ?? "")
            .Split(Path.PathSeparator)
            .Where(Path.IsPathFullyQualified)
            .Select(directory => Path.Combine(directory, file))
            .FirstOrDefault(IsExecutable)
            ?? throw new ProducerRefusal("A required command is not installed");
    }

    private static bool IsExecutable(string path)
    {
        const UnixFileMode execute =
            UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
        return File.Exists(path)
            && (OperatingSystem.IsWindows() || (File.GetUnixFileMode(path) & execute) != 0);
    }

    private static async Task<byte[]> ReadOutputAsync(
        Process process,
        CancellationToken cancellationToken
    )
    {
        var errors = process.StandardError.BaseStream.CopyToAsync(Stream.Null, cancellationToken);
        var output = await BoundedStream.ReadAsync(
            process.StandardOutput.BaseStream,
            StrictJson.ResponseLimit,
            "Command output exceeds limit",
            cancellationToken
        );
        await errors;
        return output;
    }

    private static async Task StopAsync(Process process)
    {
        if (process.HasExited)
            return;
        process.Kill(entireProcessTree: true);
        await process.WaitForExitAsync(CancellationToken.None);
    }
}

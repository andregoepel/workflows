using System.Text;

namespace AndreGoepel.Workflows.Producer;

internal static class ArtifactRetentionCommand
{
    internal const string Refusal =
        "Retention diagnosis refused. Check run, observation files and service availability.";

    private const string Usage =
        "Expected artifact-retention with preflight SHA, observe RUN ATTEMPT SHA OUTPUT [--completed] or compare FIRST REPEATED";

    internal static Task<string> RunAsync(
        string[] arguments,
        CommandHost host,
        TextWriter output,
        CancellationToken cancellationToken
    ) =>
        arguments switch
        {
            ["preflight", var commit] => CheckReadinessAsync(host, commit, cancellationToken),
            ["observe", var run, var attempt, var commit, var path] => ObserveAsync(
                host,
                new(IdentityPatterns.ParseNumber(run), IdentityPatterns.ParseNumber(attempt)),
                commit,
                path,
                completed: false,
                output,
                cancellationToken
            ),
            ["observe", var run, var attempt, var commit, var path, "--completed"] => ObserveAsync(
                host,
                new(IdentityPatterns.ParseNumber(run), IdentityPatterns.ParseNumber(attempt)),
                commit,
                path,
                completed: true,
                output,
                cancellationToken
            ),
            ["compare", var first, var repeated] => CompareAsync(
                first,
                repeated,
                cancellationToken
            ),
            _ => throw new ProducerRefusal(Usage),
        };

    private static async Task<string> CheckReadinessAsync(
        CommandHost host,
        string commit,
        CancellationToken cancellationToken
    ) => Text(await CreateProbe(host).CheckReadinessAsync(commit, cancellationToken));

    private static async Task<string> ObserveAsync(
        CommandHost host,
        RunAttempt run,
        string commit,
        string path,
        bool completed,
        TextWriter output,
        CancellationToken cancellationToken
    )
    {
        var snapshot = await CreateProbe(host).ObserveAsync(run, commit, cancellationToken);
        var document = snapshot.Write();
        // A missing artifact is the finding of this diagnosis, so it is recorded before any refusal.
        await using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
            await file.WriteAsync(document, cancellationToken);
        await output.WriteLineAsync(Text(document));
        var artifact = snapshot.RequireRetained(completed);
        return $"Diagnostic artifact {artifact.Id} is retained in attempt {run.Attempt}";
    }

    private static async Task<string> CompareAsync(
        string first,
        string repeated,
        CancellationToken cancellationToken
    )
    {
        var original = RetentionSnapshot.Read(
            await File.ReadAllBytesAsync(first, cancellationToken)
        );
        var artifact = original.RequireRetainedBy(
            RetentionSnapshot.Read(await File.ReadAllBytesAsync(repeated, cancellationToken))
        );
        return Text(
            CanonicalJson.Write(json =>
            {
                json.WriteNumber("artifact_id", artifact.Id);
                json.WriteBoolean("artifact_retained", true);
                json.WriteBoolean("deployment_evidence", false);
                json.WriteNumber("run_id", original.Run.Id);
            })
        );
    }

    private static RetentionProbe CreateProbe(CommandHost host) =>
        new(
            new GitHubApi(
                new(host.Client),
                RetentionSnapshot.Repository,
                host.Required("GH_TOKEN")
            ),
            host.Time
        );

    private static string Text(byte[] document) => Encoding.UTF8.GetString(document).TrimEnd('\n');
}

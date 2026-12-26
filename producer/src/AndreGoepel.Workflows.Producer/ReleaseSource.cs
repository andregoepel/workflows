namespace AndreGoepel.Workflows.Producer;

/// <summary>Resolves the live release tag and requires the released commit to remain on main.</summary>
internal sealed class ReleaseSource(IGitHubReader github, BuildConfiguration configuration)
{
    private const int MostAnnotations = 8;

    internal async Task RequireAsync(PublishedRelease release, CancellationToken cancellationToken)
    {
        var live = PublishedRelease.Read(
            await github.ReadAsync(GitHubPaths.Release(release.Id), cancellationToken)
        );
        ProducerRefusal.Unless(live == release, "Release changed since publication");
        await RequireTagAsync(release.Version.Tag, cancellationToken);
        await RequireAncestorOfMainAsync(cancellationToken);
    }

    private async Task RequireTagAsync(string tag, CancellationToken cancellationToken)
    {
        var reference = await github.ReadAsync(GitHubPaths.Tag(tag), cancellationToken);
        ProducerRefusal.Unless(reference.Text("ref") == "refs/tags/" + tag, "Tag ref mismatch");
        var target = reference.Member("object");
        for (var depth = 0; depth < MostAnnotations && target.Text("type") == "tag"; depth++)
        {
            var identity = target.Text("sha");
            ProducerRefusal.Unless(IdentityPatterns.Commit.IsMatch(identity), "Invalid identity");
            var annotation = await github.ReadAsync(
                GitHubPaths.Annotation(identity),
                cancellationToken
            );
            ProducerRefusal.Unless(annotation.Text("sha") == identity, "Tag object mismatch");
            target = annotation.Member("object");
        }
        ProducerRefusal.Unless(
            target.Text("type") == "commit" && target.Text("sha") == configuration.Commit,
            "Release tag moved or annotation chain exceeds limit"
        );
    }

    private async Task RequireAncestorOfMainAsync(CancellationToken cancellationToken)
    {
        var comparison = await github.ReadAsync(
            GitHubPaths.CompareWithMain(configuration.Commit),
            cancellationToken
        );
        ProducerRefusal.Unless(
            (comparison.Text("status") is "ahead" or "identical")
                && comparison.Member("merge_base_commit").Text("sha") == configuration.Commit
                && comparison.Member("base_commit").Text("sha") == configuration.Commit,
            "Release commit is not on main"
        );
    }
}

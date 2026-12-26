namespace AndreGoepel.Workflows.Producer;

/// <summary>A SemVer 2.0.0 tag; SemVer never contains '_', so replacing '+' keeps registry tags unambiguous.</summary>
internal sealed record ReleaseVersion(string Tag, bool IsPrerelease)
{
    private const int LongestTag = 128;

    internal string RegistryTag => Tag.Replace('+', '_');

    internal static ReleaseVersion Parse(string tag)
    {
        ProducerRefusal.Unless(tag.Length <= LongestTag, "Invalid release tag");
        var match = IdentityPatterns.ReleaseTag.Match(tag);
        ProducerRefusal.Unless(match.Success, "Invalid release tag");
        return new(tag, match.Groups["prerelease"].Success);
    }
}

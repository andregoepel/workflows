namespace AndreGoepel.Workflows.Producer;

internal static class SourcePath
{
    /// <summary>Resolves a validated relative path and refuses links, so the build cannot leave the checkout.</summary>
    internal static string Resolve(string source, string relative)
    {
        var path = Path.GetFullPath(source);
        if (relative == ".")
            return path;
        foreach (var part in relative.Split('/'))
        {
            path = Path.Combine(path, part);
            ProducerRefusal.Unless(
                new FileInfo(path).LinkTarget is null,
                "Build path must not contain links"
            );
        }
        return path;
    }
}

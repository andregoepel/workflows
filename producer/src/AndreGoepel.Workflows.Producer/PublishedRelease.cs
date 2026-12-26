using System.Text.Json;

namespace AndreGoepel.Workflows.Producer;

internal sealed record PublishedRelease(long Id, ReleaseVersion Version, string PublishedAt)
{
    internal static PublishedRelease Read(JsonElement value)
    {
        var id = value.Number("id");
        var version = ReleaseVersion.Parse(value.Text("tag_name"));
        ProducerRefusal.Unless(
            value.Member("draft").ValueKind == JsonValueKind.False
                && value.Member("prerelease").ValueKind
                    == (version.IsPrerelease ? JsonValueKind.True : JsonValueKind.False)
                && value.OptionalText("published_at") is { } publishedAt
                && IdentityPatterns.Timestamp.IsMatch(publishedAt),
            "Release must be published with matching prerelease status"
        );
        return new(id, version, value.Text("published_at"));
    }
}

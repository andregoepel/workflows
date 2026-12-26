using System.Text.Json;

namespace AndreGoepel.Workflows.Producer;

internal sealed record ArtifactOwner(
    long RunId,
    long RepositoryId,
    long HeadRepositoryId,
    string? HeadBranch,
    string Commit
)
{
    internal static ArtifactOwner Read(JsonElement value) =>
        new(
            value.Number("id"),
            value.Number("repository_id"),
            value.Number("head_repository_id"),
            value.OptionalText("head_branch"),
            value.Text("head_sha")
        );

    internal void Write(Utf8JsonWriter json)
    {
        json.WriteStartObject("workflow_run");
        json.WriteString("head_branch", HeadBranch);
        json.WriteNumber("head_repository_id", HeadRepositoryId);
        json.WriteString("head_sha", Commit);
        json.WriteNumber("id", RunId);
        json.WriteNumber("repository_id", RepositoryId);
        json.WriteEndObject();
    }
}

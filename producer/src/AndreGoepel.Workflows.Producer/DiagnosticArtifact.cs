using System.Text.Json;

namespace AndreGoepel.Workflows.Producer;

internal sealed record DiagnosticArtifact(
    long Id,
    string Name,
    long Size,
    string? Digest,
    bool IsExpired,
    string CreatedAt,
    string ExpiresAt,
    ArtifactOwner Owner
)
{
    internal static DiagnosticArtifact Read(JsonElement value) =>
        new(
            value.Number("id"),
            value.Text("name"),
            value.Count("size_in_bytes"),
            value.OptionalText("digest"),
            value.Flag("expired"),
            value.Text("created_at"),
            value.Text("expires_at"),
            ArtifactOwner.Read(value.Member("workflow_run"))
        );

    internal void Write(Utf8JsonWriter json)
    {
        json.WriteStartObject();
        json.WriteString("created_at", CreatedAt);
        json.WriteString("digest", Digest);
        json.WriteBoolean("expired", IsExpired);
        json.WriteString("expires_at", ExpiresAt);
        json.WriteNumber("id", Id);
        json.WriteString("name", Name);
        json.WriteNumber("size_in_bytes", Size);
        Owner.Write(json);
        json.WriteEndObject();
    }
}

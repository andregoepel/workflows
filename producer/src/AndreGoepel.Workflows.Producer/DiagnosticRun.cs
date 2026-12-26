using System.Text.Json;

namespace AndreGoepel.Workflows.Producer;

internal sealed record DiagnosticRun(
    long Id,
    long Attempt,
    string Commit,
    string Event,
    string Path,
    string Status,
    string? Conclusion
)
{
    internal static DiagnosticRun Read(JsonElement value) =>
        new(
            value.Number("id"),
            value.Number("run_attempt"),
            value.Text("head_sha"),
            value.Text("event"),
            value.Text("path"),
            value.Text("status"),
            value.OptionalText("conclusion")
        );

    internal void Write(Utf8JsonWriter json)
    {
        json.WriteStartObject("run");
        json.WriteString("conclusion", Conclusion);
        json.WriteString("event", Event);
        json.WriteString("head_sha", Commit);
        json.WriteNumber("id", Id);
        json.WriteString("path", Path);
        json.WriteNumber("run_attempt", Attempt);
        json.WriteString("status", Status);
        json.WriteEndObject();
    }
}

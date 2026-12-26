using System.Text.Encodings.Web;
using System.Text.Json;

namespace AndreGoepel.Workflows.Producer;

/// <summary>Writes bounded documents with two spaces and a final line feed; callers write their keys sorted.</summary>
internal static class CanonicalJson
{
    // Validated identities contain only ASCII characters that need no escaping.
    private static readonly JsonWriterOptions Format = new()
    {
        Indented = true,
        IndentSize = 2,
        NewLine = "\n",
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    internal static byte[] Write(Action<Utf8JsonWriter> writeMembers)
    {
        using var output = new MemoryStream();
        using (var json = new Utf8JsonWriter(output, Format))
        {
            json.WriteStartObject();
            writeMembers(json);
            json.WriteEndObject();
        }
        output.WriteByte((byte)'\n');
        ProducerRefusal.Unless(
            output.Length <= StrictJson.DocumentLimit,
            "Manifest exceeds 64 KiB"
        );
        return output.ToArray();
    }
}

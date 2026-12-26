using System.Runtime.InteropServices;
using System.Text.Json;

namespace AndreGoepel.Workflows.Producer;

/// <summary>Reads bounded JSON and refuses duplicate keys, coerced types and non-integer numbers.</summary>
internal static class StrictJson
{
    internal const int DocumentLimit = 64 * 1024;
    internal const int ResponseLimit = 2 * 1024 * 1024;
    internal const long LargestNumber = 9007199254740991;

    private static readonly JsonDocumentOptions Options = new()
    {
        AllowDuplicateProperties = false,
        MaxDepth = 64,
    };

    internal static JsonElement Parse(ReadOnlyMemory<byte> raw, int limit = DocumentLimit)
    {
        ProducerRefusal.Unless(raw.Length <= limit, "JSON exceeds limit");
        try
        {
            using var document = JsonDocument.Parse(raw, Options);
            RequireIntegers(document.RootElement);
            return document.RootElement.Clone();
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException)
        {
            throw new ProducerRefusal("Invalid JSON document");
        }
    }

    extension(JsonElement value)
    {
        internal JsonElement Member(string name)
        {
            ProducerRefusal.Unless(
                value.ValueKind == JsonValueKind.Object,
                "Unexpected JSON structure"
            );
            ProducerRefusal.Unless(value.TryGetProperty(name, out var member), "Missing field");
            return member;
        }

        internal string Text(string name) =>
            value.OptionalText(name) ?? throw new ProducerRefusal("Unexpected field type");

        internal string? OptionalText(string name)
        {
            var member = value.Member(name);
            ProducerRefusal.Unless(
                member.ValueKind is JsonValueKind.String or JsonValueKind.Null,
                "Unexpected field type"
            );
            try
            {
                return member.GetString();
            }
            catch (InvalidOperationException)
            {
                throw new ProducerRefusal("Invalid JSON text");
            }
        }

        internal long Number(string name)
        {
            var number = value.Count(name);
            ProducerRefusal.Unless(number > 0, "Invalid number");
            return number;
        }

        internal long Count(string name)
        {
            var member = value.Member(name);
            ProducerRefusal.Unless(
                member.ValueKind == JsonValueKind.Number
                    && member.TryGetInt64(out var number)
                    && number is >= 0 and <= LargestNumber,
                "Invalid number"
            );
            return member.GetInt64();
        }

        internal bool Flag(string name)
        {
            var member = value.Member(name);
            ProducerRefusal.Unless(
                member.ValueKind is JsonValueKind.True or JsonValueKind.False,
                "Unexpected field type"
            );
            return member.GetBoolean();
        }

        internal IReadOnlyList<JsonElement> Items(string name)
        {
            var member = value.Member(name);
            ProducerRefusal.Unless(
                member.ValueKind == JsonValueKind.Array,
                "Unexpected field type"
            );
            return [.. member.EnumerateArray()];
        }

        internal IReadOnlyList<JsonProperty> Properties()
        {
            ProducerRefusal.Unless(
                value.ValueKind == JsonValueKind.Object,
                "Unexpected JSON structure"
            );
            return [.. value.EnumerateObject()];
        }

        internal void RequireFields(params ReadOnlySpan<string> names)
        {
            var actual = value.Properties();
            ProducerRefusal.Unless(actual.Count == names.Length, "Invalid fields");
            foreach (var name in names)
                ProducerRefusal.Unless(value.TryGetProperty(name, out _), "Invalid fields");
        }
    }

    private static void RequireIntegers(JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var member in value.EnumerateObject())
                    RequireIntegers(member.Value);
                break;
            case JsonValueKind.Array:
                foreach (var item in value.EnumerateArray())
                    RequireIntegers(item);
                break;
            case JsonValueKind.Number:
                ProducerRefusal.Unless(
                    JsonMarshal.GetRawUtf8Value(value).IndexOfAny(".eE"u8) < 0,
                    "Non-integer JSON number"
                );
                break;
        }
    }
}

using System.Text.Encodings.Web;
using System.Text.Json;

namespace AndreGoepel.Workflows.Producer;

/// <summary>Writes the canonical generation-2 document: sorted keys, two spaces and a final line feed.</summary>
internal static class DeploymentManifest
{
    internal const string FileName = "deployment-manifest.json";

    // Validated identities contain only ASCII characters that need no escaping.
    private static readonly JsonWriterOptions Format = new()
    {
        Indented = true,
        IndentSize = 2,
        NewLine = "\n",
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    internal static byte[] Write(
        BuildConfiguration configuration,
        RunTicket build,
        IReadOnlyDictionary<string, RunAttempt> gates,
        string digest
    )
    {
        ProducerRefusal.Unless(IdentityPatterns.Digest.IsMatch(digest), "Invalid identity");
        using var output = new MemoryStream();
        using (var json = new Utf8JsonWriter(output, Format))
        {
            json.WriteStartObject();
            json.WriteString("app_id", configuration.AppId);
            WriteBuild(json, configuration.Build, build);
            WriteGates(json, configuration.Gates, gates);
            WriteImage(json, configuration, digest);
            json.WriteString("kind", "deployment-manifest");
            json.WriteNumber("schema", 2);
            WriteSource(json, configuration);
            json.WriteEndObject();
        }
        output.WriteByte((byte)'\n');
        ProducerRefusal.Unless(
            output.Length <= StrictJson.DocumentLimit,
            "Manifest exceeds 64 KiB"
        );
        return output.ToArray();
    }

    private static void WriteBuild(Utf8JsonWriter json, WorkflowIdentity workflow, RunTicket build)
    {
        json.WriteStartObject("build");
        json.WriteNumber("attempt", build.Attempt);
        json.WriteNumber("number", build.Number);
        json.WriteNumber("run_id", build.RunId);
        WriteWorkflow(json, workflow);
        json.WriteEndObject();
    }

    private static void WriteGates(
        Utf8JsonWriter json,
        IReadOnlyList<MandatoryGate> configured,
        IReadOnlyDictionary<string, RunAttempt> gates
    )
    {
        json.WriteStartObject("gates");
        foreach (var gate in configured.OrderBy(gate => gate.Name, StringComparer.Ordinal))
        {
            json.WriteStartObject(gate.Name);
            json.WriteNumber("attempt", gates[gate.Name].Attempt);
            json.WriteNumber("run_id", gates[gate.Name].RunId);
            WriteWorkflow(json, gate.Workflow);
            json.WriteEndObject();
        }
        json.WriteEndObject();
    }

    private static void WriteImage(
        Utf8JsonWriter json,
        BuildConfiguration configuration,
        string digest
    )
    {
        json.WriteStartObject("image");
        json.WriteString("platform", "linux/amd64");
        json.WriteString("reference", $"{configuration.Image}@{digest}");
        json.WriteString("revision", configuration.Commit);
        json.WriteEndObject();
    }

    private static void WriteSource(Utf8JsonWriter json, BuildConfiguration configuration)
    {
        json.WriteStartObject("source");
        json.WriteString("branch", "main");
        json.WriteStartObject("repository");
        json.WriteNumber("id", configuration.Repository.Id);
        json.WriteString("name", configuration.Repository.Name);
        json.WriteEndObject();
        json.WriteString("sha", configuration.Commit);
        json.WriteEndObject();
    }

    private static void WriteWorkflow(Utf8JsonWriter json, WorkflowIdentity workflow)
    {
        json.WriteStartObject("workflow");
        json.WriteNumber("id", workflow.Id);
        json.WriteString("path", workflow.Path);
        json.WriteEndObject();
    }
}

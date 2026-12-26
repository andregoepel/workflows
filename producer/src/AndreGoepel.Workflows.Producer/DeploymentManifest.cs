using System.Text.Json;

namespace AndreGoepel.Workflows.Producer;

/// <summary>Writes the canonical generation-2 document with sorted keys.</summary>
internal static class DeploymentManifest
{
    internal const string FileName = "deployment-manifest.json";

    internal static byte[] Write(
        BuildConfiguration configuration,
        RunTicket build,
        IReadOnlyDictionary<string, RunAttempt> gates,
        string digest
    )
    {
        ProducerRefusal.Unless(IdentityPatterns.Digest.IsMatch(digest), "Invalid identity");
        return CanonicalJson.Write(json =>
        {
            json.WriteString("app_id", configuration.AppId);
            WriteBuild(json, configuration.Build, build);
            WriteGates(json, configuration.Gates, gates);
            WriteImage(json, configuration, digest);
            json.WriteString("kind", "deployment-manifest");
            json.WriteNumber("schema", 2);
            WriteSource(json, configuration);
        });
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

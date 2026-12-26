using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AndreGoepel.Workflows.Producer.Tests;

/// <summary>Serves the mutable GitHub state of one repository; tests change single fields to create drift.</summary>
internal sealed class FakeGitHub : IGitHubApi
{
    internal FakeGitHub(BuildConfiguration? configuration = null)
    {
        Configuration = configuration ?? TestData.Configuration;
        Build = Run(Configuration.Build, TestData.Build, "in_progress", null);
        Builds.Add(Build);
        var ticket = new RunTicket(5001, 1, 40);
        foreach (var gate in Configuration.Gates)
        {
            Gates[gate.Name] = Run(gate.Workflow, ticket);
            Attempts[ticket.RunId] = Gates[gate.Name];
            ticket = new(ticket.RunId + 2, 1, 40);
        }
        Attempts[TestData.Origin.RunId] = Run(Configuration.Build, TestData.Origin);
        foreach (var workflow in Workflows())
            Identities[workflow.Id] = new()
            {
                ["id"] = workflow.Id,
                ["path"] = workflow.Path,
                ["state"] = "active",
            };
    }

    internal BuildConfiguration Configuration { get; }
    internal JsonObject Repository { get; } =
        new()
        {
            ["full_name"] = "example-org/atlas",
            ["id"] = 1001,
            ["default_branch"] = "main",
        };
    internal JsonObject Build { get; }
    internal List<JsonObject> Builds { get; } = [];
    internal Dictionary<string, JsonObject> Gates { get; } = [];
    internal JsonObject Ci => Gates["ci"];
    internal List<JsonObject> OlderGateRuns { get; } = [];
    internal Dictionary<long, JsonObject> Attempts { get; } = [];
    internal Dictionary<long, JsonObject> Identities { get; } = [];
    internal List<JsonObject> Artifacts { get; } = [];
    internal byte[] Archive { get; private set; } = [];
    internal List<string> Calls { get; } = [];

    public int Remaining => GitHubApi.Allowance;

    public Task<JsonElement> ReadAsync(string path, CancellationToken cancellationToken) =>
        Task.FromResult(StrictJson.Parse(Respond(path), StrictJson.ResponseLimit));

    public Task<byte[]> DownloadArtifactAsync(long artifactId, CancellationToken cancellationToken)
    {
        Assert.Equal(6001, artifactId);
        return Task.FromResult(Archive);
    }

    internal byte[] Respond(string path)
    {
        Calls.Add(path);
        return JsonSerializer.SerializeToUtf8Bytes(Select(path));
    }

    internal static JsonObject Run(
        WorkflowIdentity workflow,
        RunTicket ticket,
        string status = "completed",
        string? conclusion = "success"
    ) =>
        new()
        {
            ["id"] = ticket.RunId,
            ["run_attempt"] = ticket.Attempt,
            ["run_number"] = ticket.Number,
            ["workflow_id"] = workflow.Id,
            ["path"] = workflow.Path,
            ["repository"] = Owner(),
            ["head_repository"] = Owner(),
            ["head_sha"] = TestData.Commit,
            ["head_branch"] = "main",
            ["event"] = "push",
            ["status"] = status,
            ["conclusion"] = conclusion,
        };

    internal static JsonObject Owner(string name = "example-org/atlas", long id = 1001) =>
        new() { ["full_name"] = name, ["id"] = id };

    internal void RetainManifest(byte[]? manifest = null) =>
        RetainArchive((DeploymentManifest.FileName, manifest ?? OriginalManifest()));

    internal byte[] OriginalManifest() =>
        DeploymentManifest.Write(
            Configuration,
            TestData.Origin,
            Gates.ToDictionary(
                gate => gate.Key,
                gate => new RunAttempt((long)gate.Value["id"]!, (long)gate.Value["run_attempt"]!)
            ),
            TestData.Digest
        );

    internal void RetainArchive(params (string Name, byte[] Content)[] entries)
    {
        using var buffer = new MemoryStream();
        using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, content) in entries)
            {
                using var entry = archive.CreateEntry(name).Open();
                entry.Write(content);
            }
        RetainBytes(buffer.ToArray());
    }

    internal void RetainBytes(byte[] archive)
    {
        Archive = archive;
        Artifacts.Clear();
        Artifacts.Add(
            new()
            {
                ["id"] = 6001,
                ["name"] = "deployment-manifest-v2",
                ["size_in_bytes"] = archive.Length,
                ["digest"] = "sha256:" + Convert.ToHexStringLower(SHA256.HashData(archive)),
                ["expired"] = false,
                ["created_at"] = "2020-01-01T00:00:00Z",
                ["expires_at"] = "2099-01-01T00:00:00Z",
                ["workflow_run"] = new JsonObject
                {
                    ["id"] = 5000,
                    ["repository_id"] = 1001,
                    ["head_repository_id"] = 1001,
                    ["head_branch"] = "main",
                    ["head_sha"] = TestData.Commit,
                },
            }
        );
    }

    private IEnumerable<WorkflowIdentity> Workflows() =>
        [Configuration.Build, .. Configuration.Gates.Select(gate => gate.Workflow)];

    private JsonNode Select(string path)
    {
        if (path.Length == 0)
            return Repository;
        var parts = path.Split('?')[0].Split('/');
        var id = long.Parse(parts[3], System.Globalization.CultureInfo.InvariantCulture);
        return parts switch
        {
            [_, _, "workflows", _] => Identities[id],
            [_, _, "workflows", _, "runs"] => List("workflow_runs", RunsOf(id)),
            [_, _, "runs", _, "artifacts"] => List("artifacts", Artifacts),
            [_, _, "runs", _, "attempts", _] => Attempts[id],
            _ => id == TestData.Build.RunId
                ? Build
                : Builds.Concat(Gates.Values).Single(run => (long)run["id"]! == id),
        };
    }

    private IReadOnlyList<JsonObject> RunsOf(long workflow)
    {
        if (workflow == Configuration.Build.Id)
            return Builds;
        var name = Configuration.Gates.Single(gate => gate.Workflow.Id == workflow).Name;
        return Gates.TryGetValue(name, out var gate) ? [.. OlderGateRuns, gate] : [];
    }

    private static JsonObject List(string name, IReadOnlyList<JsonObject> items) =>
        new()
        {
            ["total_count"] = items.Count,
            [name] = new JsonArray([.. items.Select(item => item.DeepClone())]),
        };
}

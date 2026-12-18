using System.Text.Json;
using System.Text.Json.Serialization;

namespace AndreGoepel.Workflows.Sonar;

internal sealed record AnalysisContract(
    string Sdk,
    string ServerVersion,
    string Gate,
    string Solution,
    Dictionary<string, int> Tests,
    string[] CoverageAnchors,
    string[] SourceExclusions
)
{
    public string CentralServerId { get; init; } = "";
    public bool ExcludeSampleAndScriptCoverage { get; init; }
    public string[] SeparateE2ETestProjects { get; init; } = [];

    internal bool MatchesTestInventory(HashSet<string> projects) =>
        SeparateE2ETestProjects is not null
        && projects.Count == Tests.Count + SeparateE2ETestProjects.Length
        && SeparateE2ETestProjects.All(project =>
            project is not null
            && project.EndsWith("E2ETests", StringComparison.Ordinal)
            && !Tests.ContainsKey(project)
        )
        && projects.SetEquals(Tests.Keys.Concat(SeparateE2ETestProjects));
}

internal sealed record CoverageEvidence(
    string[] MappedSources,
    string[] ExecutedSources,
    [property: JsonIgnore] Dictionary<string, string> SourceChecksums
);

internal sealed record TestEvidence(int Discovered, int Passed, CoverageEvidence Coverage);

internal sealed class AnalysisSummary
{
    public int SchemaVersion { get; } = 2;
    public bool ReleaseEligible { get; } = false;
    public string State { get; set; } = "failed";

    public string Platform { get; } = Environment.OSVersion.Platform.ToString();
    public required string Project { get; init; }
    public required string ServerId { get; init; }
    public required string Sdk { get; init; }

    public DateTimeOffset StartedAt { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset FinishedAt { get; set; }

    public string? SourceSha256 { get; set; }
    public string? ContractSha256 { get; set; }

    public string[] AnalyzedProjects { get; set; } = [];
    public Dictionary<string, TestEvidence> Tests { get; } = new(StringComparer.Ordinal);

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TestFailureEvidence? TestFailure { get; set; }

    public CoverageEvidence? Coverage { get; set; }

    public string? TaskId { get; set; }
    public string? AnalysisId { get; set; }
    public int? ScannerExitCode { get; set; }

    public JsonElement? Gate { get; set; }
    public Dictionary<string, string> Measures { get; set; } = new(StringComparer.Ordinal);
}

internal static class JsonFormat
{
    internal static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };
}

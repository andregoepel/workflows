using System.Text.Json.Nodes;

namespace AndreGoepel.Workflows.Producer.Tests;

public sealed class RunHistoryTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ObserveGates_SeparateE2EGate_IsMandatoryAndPinsItsAttempt()
    {
        // Arrange
        var configuration = TestData.Configuration with { Gates = [TestData.Ci, TestData.E2E] };
        var github = new FakeGitHub(configuration);
        github.Gates["e2e"]["run_attempt"] = 2;
        var history = new RunHistory(configuration, TestData.Build);
        var pinned = new Dictionary<string, RunTicket>();

        // Act
        var ready = await history.ObserveGatesAsync(github, pinned, Token);
        github.Gates["e2e"]["conclusion"] = "skipped";

        // Assert
        Assert.True(ready);
        Assert.Equal(["ci", "e2e"], pinned.Keys.Order());
        Assert.Equal(2, pinned["e2e"].Attempt);
        await RefusesAsync("Run did not succeed", () =>
            history.RecheckAsync(github, pinned, Token)
        );
    }

    public static TheoryData<string, string> ForeignRunFields =>
        new()
        {
            { "event", "\"pull_request\"" },
            { "event", "\"workflow_dispatch\"" },
            { "head_branch", "\"feature\"" },
            { "head_branch", "null" },
            { "head_sha", "\"cccccccccccccccccccccccccccccccccccccccc\"" },
            { "path", "\".github/workflows/other.yml\"" },
            { "workflow_id", "3009" },
            { "run_attempt", "true" },
            { "repository", """{"full_name":"example-org/atlas","id":1002}""" },
            { "head_repository", """{"full_name":"fork/atlas","id":1002}""" },
            { "head_repository", """{"full_name":"fork/atlas","id":1001}""" },
            { "head_repository", "null" },
        };

    [Theory]
    [MemberData(nameof(ForeignRunFields))]
    public async Task ObserveGates_ForeignProvenance_NeverPasses(string field, string value)
    {
        // Arrange
        var github = new FakeGitHub();
        github.Ci[field] = JsonNode.Parse(value);

        // Act / Assert
        await Assert.ThrowsAsync<ProducerRefusal>(() => ObserveAsync(github));
    }

    [Theory]
    [InlineData("failure")]
    [InlineData("cancelled")]
    [InlineData("skipped")]
    [InlineData("neutral")]
    [InlineData("timed_out")]
    [InlineData("action_required")]
    [InlineData(null)]
    public async Task ObserveGates_UnsuccessfulConclusion_Refuses(string? conclusion)
    {
        // Arrange
        var github = new FakeGitHub();
        github.Ci["conclusion"] = conclusion;

        // Act / Assert
        await RefusesAsync("Run did not succeed", () => ObserveAsync(github));
    }

    [Theory]
    [InlineData("completed_with_errors", null)]
    [InlineData("in_progress", "success")]
    public async Task ObserveGates_UnsupportedState_Refuses(string status, string? conclusion)
    {
        // Arrange
        var github = new FakeGitHub();
        github.Ci["status"] = status;
        github.Ci["conclusion"] = conclusion;

        // Act / Assert
        await RefusesAsync("Unsupported gate state", () => ObserveAsync(github));
    }

    [Fact]
    public async Task ObserveGates_NewestRunFailed_DoesNotFallBackToOlderSuccess()
    {
        // Arrange
        var github = new FakeGitHub();
        github.OlderGateRuns.Add(FakeGitHub.Run(TestData.Ci.Workflow, new(4999, 1, 39)));
        github.Ci["conclusion"] = "failure";

        // Act / Assert
        await RefusesAsync("Run did not succeed", () => ObserveAsync(github));
    }

    [Theory]
    [InlineData("rerun", "Gate run or attempt changed")]
    [InlineData("newer", "Gate run or attempt changed")]
    [InlineData("missing", "Previously observed gate disappeared")]
    public async Task Recheck_GateChangedAfterSuccess_Refuses(string change, string refusal)
    {
        // Arrange
        var github = new FakeGitHub();
        var history = new RunHistory(TestData.Configuration, TestData.Build);
        var pinned = new Dictionary<string, RunTicket>();
        Assert.True(await history.ObserveGatesAsync(github, pinned, Token));

        // Act
        if (change == "rerun")
            github.Ci["run_attempt"] = 2;
        else if (change == "newer")
            github.Gates["ci"] = FakeGitHub.Run(TestData.Ci.Workflow, new(5011, 1, 44));
        else
            github.Gates.Clear();

        // Assert
        await RefusesAsync(refusal, () => history.RecheckAsync(github, pinned, Token));
    }

    [Fact]
    public async Task Recheck_IncompletePinnedGates_Refuses()
    {
        // Arrange
        var github = new FakeGitHub();
        var history = new RunHistory(TestData.Configuration, TestData.Build);

        // Act / Assert
        await RefusesAsync("Mandatory gate no longer successful", () =>
            history.RecheckAsync(github, new Dictionary<string, RunTicket>(), Token)
        );
    }

    [Theory]
    [InlineData("rerun", "Current build attempt changed or stopped")]
    [InlineData("stopped", "Current build attempt changed or stopped")]
    [InlineData("newer", "Newer build superseded this run")]
    [InlineData("branch", "Expected main default branch")]
    [InlineData("repository", "Fork or repository mismatch")]
    public async Task RequireCurrentBuild_ChangedState_Refuses(string change, string refusal)
    {
        // Arrange
        var github = new FakeGitHub();
        switch (change)
        {
            case "rerun":
                github.Build["run_attempt"] = 2;
                break;
            case "stopped":
                github.Build["status"] = "completed";
                github.Build["conclusion"] = "cancelled";
                break;
            case "newer":
                github.Builds.Add(FakeGitHub.Run(TestData.Configuration.Build, new(5010, 1, 43)));
                break;
            case "branch":
                github.Repository["default_branch"] = "trunk";
                break;
            default:
                github.Repository["id"] = 1002;
                break;
        }
        var history = new RunHistory(TestData.Configuration, TestData.Build);

        // Act / Assert
        await RefusesAsync(refusal, () => history.RequireCurrentBuildAsync(github, Token));
    }

    [Theory]
    [InlineData("path", ".github/workflows/renamed.yml")]
    [InlineData("state", "disabled_manually")]
    public async Task ObserveGates_WorkflowIdentityDrift_Refuses(string field, string value)
    {
        // Arrange
        var github = new FakeGitHub();
        github.Identities[TestData.Ci.Workflow.Id][field] = value;

        // Act / Assert
        await RefusesAsync("Workflow identity is not active", () => ObserveAsync(github));
    }

    [Theory]
    [InlineData(101, 0, "Incomplete run history")]
    [InlineData(1, 0, "Incomplete run history")]
    [InlineData(1, 2, "Incomplete run history")]
    [InlineData(2, 2, "Ambiguous run history")]
    [InlineData(101, 101, "Incomplete run history")]
    public async Task ObserveGates_TruncatedOrAmbiguousHistory_Refuses(
        int total,
        int returned,
        string refusal
    )
    {
        // Arrange
        var github = new FakeGitHub();
        var reader = new ListingReader(github, total, returned);
        var history = new RunHistory(TestData.Configuration, TestData.Build);

        // Act / Assert
        await RefusesAsync(refusal, () => history.ObserveGatesAsync(reader, [], Token));
    }

    [Fact]
    public async Task ObserveGates_RunChangesBetweenListingAndLookup_Refuses()
    {
        // Arrange
        var github = new FakeGitHub();
        var reader = new ListingReader(github, 1, 1);
        github.Ci["run_attempt"] = 2;
        var history = new RunHistory(TestData.Configuration, TestData.Build);

        // Act / Assert
        await RefusesAsync("Gate run changed during lookup", () =>
            history.ObserveGatesAsync(reader, [], Token)
        );
    }

    private static Task<bool> ObserveAsync(FakeGitHub github) =>
        new RunHistory(TestData.Configuration, TestData.Build).ObserveGatesAsync(github, [], Token);

    private static async Task RefusesAsync(string message, Func<Task> action) =>
        Assert.Equal(message, (await Assert.ThrowsAsync<ProducerRefusal>(action)).Message);

    private sealed class ListingReader(FakeGitHub github, int total, int returned) : IGitHubReader
    {
        private readonly JsonObject _listed = (JsonObject)github.Ci.DeepClone();

        public Task<System.Text.Json.JsonElement> ReadAsync(
            string path,
            CancellationToken cancellationToken
        )
        {
            if (!path.Contains("/runs?", StringComparison.Ordinal))
                return github.ReadAsync(path, cancellationToken);
            var listing = new JsonObject
            {
                ["total_count"] = total,
                ["workflow_runs"] = new JsonArray([
                    .. Enumerable.Range(0, returned).Select(_ => _listed.DeepClone()),
                ]),
            };
            return Task.FromResult(
                StrictJson.Parse(
                    System.Text.Encoding.UTF8.GetBytes(listing.ToJsonString()),
                    StrictJson.ResponseLimit
                )
            );
        }
    }
}

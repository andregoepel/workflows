namespace AndreGoepel.Workflows.Producer.Tests;

public sealed class RetentionProbeTests : IDisposable
{
    private readonly FakeRetention _github = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _github.Dispose();

    [Fact]
    public async Task CheckReadiness_IdleRepository_ReadsWithoutDispatch()
    {
        // Act
        var report = StrictJson.Parse(await CheckReadinessAsync());

        // Assert
        Assert.False(report.Flag("dispatch_performed"));
        Assert.Equal((42, 56), (report.Number("repository_id"), report.Number("workflow_id")));
        Assert.Equal("2026-12-26T00:00:00Z", report.Text("observed_at"));
        Assert.Equal(
            [
                "GET ",
                "GET /actions/permissions",
                "GET /branches/main",
                "GET /actions/workflows/artifact-retention-probe.yml",
                "GET /actions/runs?status=queued&per_page=1",
                "GET /actions/runs?status=in_progress&per_page=1",
                "GET /actions/runs?status=waiting&per_page=1",
                "GET /actions/runs?status=pending&per_page=1",
                "GET /actions/runs?status=requested&per_page=1",
            ],
            _github.Requests
        );
    }

    [Theory]
    [InlineData("repository", "full_name", "other/repository")]
    [InlineData("repository", "default_branch", "develop")]
    [InlineData("policy", "allowed_actions", "local_only")]
    [InlineData("policy", "allowed_actions", "selected")]
    [InlineData("policy", "allowed_actions", null)]
    [InlineData("workflow", "state", "disabled_manually")]
    [InlineData("workflow", "path", ".github/workflows/validate.yml")]
    public async Task CheckReadiness_DifferentPolicyOrIdentity_Refuses(
        string source,
        string field,
        string? value
    )
    {
        // Arrange
        var changed = source switch
        {
            "repository" => _github.Repository,
            "policy" => _github.Policy,
            _ => _github.Workflow,
        };
        changed[field] = value;

        // Act / Assert
        await Assert.ThrowsAsync<ProducerRefusal>(CheckReadinessAsync);
    }

    [Fact]
    public async Task CheckReadiness_DisabledActions_Refuses()
    {
        // Arrange
        _github.Policy["enabled"] = false;

        // Act / Assert
        await Assert.ThrowsAsync<ProducerRefusal>(CheckReadinessAsync);
    }

    [Fact]
    public async Task CheckReadiness_OtherMainRevision_Refuses()
    {
        // Arrange
        _github.Main["commit"]!["sha"] = new string('b', 40);

        // Act / Assert
        await Assert.ThrowsAsync<ProducerRefusal>(CheckReadinessAsync);
    }

    [Theory]
    [InlineData("queued")]
    [InlineData("in_progress")]
    [InlineData("waiting")]
    [InlineData("pending")]
    [InlineData("requested")]
    public async Task CheckReadiness_ActiveRun_Refuses(string state)
    {
        // Arrange
        _github.BusyState = state;

        // Act / Assert
        await Assert.ThrowsAsync<ProducerRefusal>(CheckReadinessAsync);
    }

    [Fact]
    public async Task Observe_StableRun_RecordsArtifactWithReadsOnly()
    {
        // Act
        var snapshot = await ObserveAsync();

        // Assert
        Assert.Equal(456, snapshot.RequireRetained(completed: true).Id);
        Assert.Equal(
            [
                "GET /actions/runs/123",
                "GET /actions/runs/123/artifacts?per_page=100",
                "GET /actions/artifacts/456",
                "GET /actions/runs/123",
            ],
            _github.Requests
        );
    }

    [Theory]
    [InlineData("run_attempt", 2)]
    [InlineData("status", "in_progress")]
    [InlineData("conclusion", "failure")]
    public async Task Observe_RunChangesMeanwhile_Refuses(string field, object value)
    {
        // Arrange
        _github.Served = path =>
        {
            if (path == "/actions/artifacts/456")
                _github.Run[field] = System.Text.Json.JsonSerializer.SerializeToNode(value);
        };

        // Act
        var refusal = await Assert.ThrowsAsync<ProducerRefusal>(() => ObserveAsync());

        // Assert
        Assert.Equal("Run changed during observation", refusal.Message);
    }

    [Fact]
    public async Task Observe_ArtifactChangesMeanwhile_Refuses()
    {
        // Arrange
        _github.Served = path =>
        {
            if (path.EndsWith("/artifacts?per_page=100", StringComparison.Ordinal))
                _github.Artifacts[0]["updated_at"] = "2026-10-15T07:01:30Z";
        };

        // Act
        var refusal = await Assert.ThrowsAsync<ProducerRefusal>(() => ObserveAsync());

        // Assert
        Assert.Equal("Artifact metadata changed during observation", refusal.Message);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task Observe_IncompleteListing_Refuses(int total)
    {
        // Arrange
        _github.ListedTotal = total;

        // Act
        var refusal = await Assert.ThrowsAsync<ProducerRefusal>(() => ObserveAsync());

        // Assert
        Assert.Equal("Incomplete artifact listing", refusal.Message);
    }

    [Fact]
    public async Task Observe_UnexpectedArtifact_Refuses()
    {
        // Arrange
        _github.Artifacts[0]["name"] = "deployment-manifest-v2";

        // Act / Assert
        await Assert.ThrowsAsync<ProducerRefusal>(() => ObserveAsync());
    }

    [Theory]
    [InlineData(124, 1, 'a')]
    [InlineData(123, 2, 'a')]
    [InlineData(123, 1, 'b')]
    public async Task Observe_OtherRunIdentity_Refuses(long run, long attempt, char commit)
    {
        // Arrange
        if (run != 123)
            _github.Run["id"] = run;

        // Act / Assert
        await Assert.ThrowsAsync<ProducerRefusal>(() => ObserveAsync(attempt, new(commit, 40)));
    }

    [Fact]
    public async Task Run_MalformedCommit_StopsBeforeAnyRequest()
    {
        // Arrange
        var commit = new string('A', 40);

        // Act / Assert
        await Assert.ThrowsAsync<ProducerRefusal>(() => ObserveAsync(commit: commit));
        await Assert.ThrowsAsync<ProducerRefusal>(() =>
            CreateProbe().CheckReadinessAsync(commit, Token)
        );
        Assert.Empty(_github.Requests);
    }

    [Fact]
    public async Task Observe_ForeignRepository_Refuses()
    {
        // Arrange
        _github.Run["repository"]!["full_name"] = "other/workflows";

        // Act / Assert
        await Assert.ThrowsAsync<ProducerRefusal>(() => ObserveAsync());
    }

    private Task<byte[]> CheckReadinessAsync() =>
        CreateProbe().CheckReadinessAsync(TestData.Commit, Token);

    private Task<RetentionSnapshot> ObserveAsync(long attempt = 1, string? commit = null) =>
        CreateProbe().ObserveAsync(new(123, attempt), commit ?? TestData.Commit, Token);

    private RetentionProbe CreateProbe() =>
        new(
            new GitHubApi(
                new(new HttpClient(_github, disposeHandler: false)),
                RetentionSnapshot.Repository,
                "secret-token"
            ),
            new SimulatedTime()
        );
}

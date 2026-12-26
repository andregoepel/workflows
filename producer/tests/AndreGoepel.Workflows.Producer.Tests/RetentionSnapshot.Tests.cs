namespace AndreGoepel.Workflows.Producer.Tests;

public sealed class RetentionSnapshotTests
{
    private static readonly DiagnosticArtifact Artifact = DiagnosticArtifact.Read(
        StrictJson.Parse(
            System.Text.Encoding.UTF8.GetBytes(FakeRetention.CreateArtifact().ToJsonString())
        )
    );

    private static readonly RetentionSnapshot First = new(
        "2026-10-15T07:01:00Z",
        42,
        new(
            123,
            1,
            TestData.Commit,
            "workflow_dispatch",
            RetentionSnapshot.WorkflowPath,
            "completed",
            "success"
        ),
        [Artifact]
    );

    private static readonly RetentionSnapshot Repeated = First with
    {
        ObservedAt = "2026-10-15T07:02:00Z",
        Run = First.Run with { Attempt = 2 },
    };

    [Fact]
    public void Compare_RetainedArtifact_IsAccepted()
    {
        // Act
        var artifact = First.RequireRetainedBy(Repeated);

        // Assert
        Assert.Equal(456, artifact.Id);
    }

    [Fact]
    public void Read_WrittenSnapshot_RestoresEveryField()
    {
        // Act
        var restored = RetentionSnapshot.Read(Repeated.Write());

        // Assert
        Assert.Equal(Repeated.Artifacts, restored.Artifacts);
        Assert.Equal(Repeated, restored with { Artifacts = Repeated.Artifacts });
    }

    [Theory]
    [InlineData("\"schema\": 1", "\"schema\": 2")]
    [InlineData("andregoepel/workflows", "other/workflows")]
    [InlineData("\"expired\": false", "\"expired\": \"no\"")]
    public void Read_OtherContract_Refuses(string original, string replacement)
    {
        // Arrange
        var document = System.Text.Encoding.UTF8.GetString(First.Write());
        Assert.Contains(original, document);

        // Act / Assert
        Assert.Throws<ProducerRefusal>(() =>
            RetentionSnapshot.Read(
                System.Text.Encoding.UTF8.GetBytes(
                    document.Replace(original, replacement, StringComparison.Ordinal)
                )
            )
        );
    }

    public static TheoryData<string> UnprovenRetention =>
        [
            "missing",
            "duplicate",
            "other id",
            "other digest",
            "no digest",
            "empty",
            "oversized",
            "recreated",
            "renamed",
            "expired",
            "elapsed",
            "other owner run",
            "other owner commit",
            "other owner repository",
            "other head repository",
            "other owner branch",
        ];

    [Theory]
    [MemberData(nameof(UnprovenRetention))]
    public void Compare_ChangedArtifact_Refuses(string variant)
    {
        // Arrange
        var owner = Artifact.Owner;
        IReadOnlyList<DiagnosticArtifact> artifacts = variant switch
        {
            "missing" => [],
            "duplicate" => [Artifact, Artifact],
            "other id" => [Artifact with { Id = 789 }],
            "other digest" => [Artifact with { Digest = TestData.OtherDigest }],
            "no digest" => [Artifact with { Digest = null }],
            "empty" => [Artifact with { Size = 0 }],
            "oversized" => [Artifact with { Size = RetentionSnapshot.LargestArtifact + 1 }],
            "recreated" => [Artifact with { CreatedAt = "2026-10-15T07:01:30Z" }],
            "renamed" => [Artifact with { Name = "deployment-manifest-v2" }],
            "expired" => [Artifact with { IsExpired = true }],
            "elapsed" => [Artifact with { ExpiresAt = "2026-10-14T00:00:00Z" }],
            "other owner run" => [Artifact with { Owner = owner with { RunId = 124 } }],
            "other owner commit" =>
            [
                Artifact with
                {
                    Owner = owner with { Commit = new('c', 40) },
                },
            ],
            "other owner repository" =>
            [
                Artifact with
                {
                    Owner = owner with { RepositoryId = 43 },
                },
            ],
            "other head repository" =>
            [
                Artifact with
                {
                    Owner = owner with { HeadRepositoryId = 43 },
                },
            ],
            _ => [Artifact with { Owner = owner with { HeadBranch = "other" } }],
        };

        // Act / Assert
        Assert.Throws<ProducerRefusal>(() =>
            First.RequireRetainedBy(Repeated with { Artifacts = artifacts })
        );
    }

    [Theory]
    [InlineData("no digest", "Unexpected artifact size or digest")]
    [InlineData("malformed digest", "Unexpected artifact size or digest")]
    [InlineData("empty", "Unexpected artifact size or digest")]
    [InlineData("oversized", "Unexpected artifact size or digest")]
    [InlineData("renamed", "Missing or expired diagnostic artifact")]
    [InlineData("expired", "Missing or expired diagnostic artifact")]
    [InlineData("elapsed", "Missing or expired diagnostic artifact")]
    [InlineData("other owner run", "Artifact ownership mismatch")]
    [InlineData("other owner commit", "Artifact ownership mismatch")]
    [InlineData("other owner repository", "Artifact ownership mismatch")]
    [InlineData("other head repository", "Artifact ownership mismatch")]
    public void RequireRetained_InvalidArtifact_RefusesByItself(string variant, string expected)
    {
        // Arrange
        var owner = Artifact.Owner;
        var changed = variant switch
        {
            "no digest" => Artifact with { Digest = null },
            "malformed digest" => Artifact with { Digest = "sha256:abc" },
            "empty" => Artifact with { Size = 0 },
            "oversized" => Artifact with { Size = RetentionSnapshot.LargestArtifact + 1 },
            "renamed" => Artifact with { Name = "deployment-manifest-v2" },
            "expired" => Artifact with { IsExpired = true },
            "elapsed" => Artifact with { ExpiresAt = First.ObservedAt },
            "other owner run" => Artifact with { Owner = owner with { RunId = 124 } },
            "other owner commit" => Artifact with { Owner = owner with { Commit = new('c', 40) } },
            "other owner repository" => Artifact with { Owner = owner with { RepositoryId = 43 } },
            _ => Artifact with { Owner = owner with { HeadRepositoryId = 43 } },
        };

        // Act
        var refusal = Assert.Throws<ProducerRefusal>(() =>
            (First with { Artifacts = [changed] }).RequireRetained(completed: false)
        );

        // Assert
        Assert.Equal(expected, refusal.Message);
    }

    [Theory]
    [InlineData("running", "Run is not successful")]
    [InlineData("failed", "Run is not successful")]
    [InlineData("no conclusion", "Run is not successful")]
    [InlineData("push", "Wrong diagnostic workflow")]
    [InlineData("other workflow", "Wrong diagnostic workflow")]
    [InlineData("third attempt", "Require original attempt and exactly one rerun")]
    [InlineData("same attempt", "Require original attempt and exactly one rerun")]
    [InlineData("bad commit", "Invalid source SHA")]
    [InlineData("other run", "Different diagnostic runs")]
    [InlineData("other commit", "Different diagnostic runs")]
    [InlineData("other repository", "Different diagnostic runs")]
    [InlineData("same time", "Observation order reversed")]
    [InlineData("earlier", "Observation order reversed")]
    public void Compare_OtherRunOrOrder_Refuses(string variant, string expected)
    {
        // Arrange
        var run = Repeated.Run;
        var changed = variant switch
        {
            "running" => Repeated with { Run = run with { Status = "in_progress" } },
            "failed" => Repeated with { Run = run with { Conclusion = "failure" } },
            "no conclusion" => Repeated with { Run = run with { Conclusion = null } },
            "push" => Repeated with { Run = run with { Event = "push" } },
            "other workflow" => Repeated with
            {
                Run = run with { Path = ".github/workflows/staging-deploy.yml" },
            },
            "third attempt" => Repeated with { Run = run with { Attempt = 3 } },
            "same attempt" => Repeated with { Run = run with { Attempt = 1 } },
            "bad commit" => Repeated with { Run = run with { Commit = "invalid" } },
            "other run" => Repeated with
            {
                Run = run with { Id = 124 },
                Artifacts = [Artifact with { Owner = Artifact.Owner with { RunId = 124 } }],
            },
            "other commit" => Repeated with
            {
                Run = run with { Commit = new('c', 40) },
                Artifacts =
                [
                    Artifact with
                    {
                        Owner = Artifact.Owner with { Commit = new('c', 40) },
                    },
                ],
            },
            "other repository" => Repeated with
            {
                RepositoryId = 43,
                Artifacts =
                [
                    Artifact with
                    {
                        Owner = Artifact.Owner with { RepositoryId = 43, HeadRepositoryId = 43 },
                    },
                ],
            },
            "same time" => Repeated with { ObservedAt = First.ObservedAt },
            _ => Repeated with { ObservedAt = "2026-10-15T07:00:30Z" },
        };

        // Act
        var refusal = Assert.Throws<ProducerRefusal>(() => First.RequireRetainedBy(changed));

        // Assert
        Assert.Equal(expected, refusal.Message);
    }

    [Fact]
    public void Compare_RerunAsOriginal_Refuses()
    {
        // Act
        var refusal = Assert.Throws<ProducerRefusal>(() => Repeated.RequireRetainedBy(Repeated));

        // Assert
        Assert.Equal("Require original attempt and exactly one rerun", refusal.Message);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void RequireRetained_RunningAttempt_IsAcceptedOnlyBeforeCompletion(
        bool completed,
        bool accepted
    )
    {
        // Arrange
        var running = First with
        {
            Run = First.Run with { Status = "in_progress", Conclusion = null },
        };

        // Act
        var error = Record.Exception(() => running.RequireRetained(completed));

        // Assert
        Assert.Equal(accepted, error is null);
    }
}

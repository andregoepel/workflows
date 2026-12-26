using System.Text.Json.Nodes;

namespace AndreGoepel.Workflows.Producer.Tests;

public sealed class ReleaseAssociatorTests : IDisposable
{
    private static readonly string CommitTag = "verified-v2-" + TestData.Commit;

    private readonly string _root = Directory.CreateTempSubdirectory("producer-").FullName;
    private readonly FakeRelease _github = new();
    private readonly PublishedRelease _release;
    private readonly Dictionary<string, string> _tags = new()
    {
        [CommitTag] = TestData.Digest,
        [TestData.Digest] = TestData.Digest,
    };
    private readonly List<string> _copies = [];
    private RunTicket _origin = TestData.Build;
    private int _inspections;
    private Action? _inspected;
    private Action? _copied;

    public ReleaseAssociatorTests() => _release = _github.Published;

    private string Output => Path.Combine(_root, "output");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task Associate_VerifiedImage_CopiesOnceAndWritesRecord()
    {
        // Act
        var association = await AssociateAsync(Output);

        // Assert
        Assert.Equal(["v1.2.3"], _copies);
        Assert.Equal(TestData.Digest, _tags["v1.2.3"]);
        Assert.Equal(TestData.Digest, association.Digest);
        Assert.Equal(association.Document(), await ReadAsync(ReleaseAssociation.DocumentName));
        Assert.Equal(association.Summary(), await ReadAsync(ReleaseAssociation.SummaryName));
    }

    [Fact]
    public async Task Associate_RetryAfterNewerMain_IsIdempotent()
    {
        // Arrange
        var first = await AssociateAsync(Output);
        _github.Release["target_commitish"] = new string('c', 40);
        _tags["verified-v2-" + new string('c', 40)] = TestData.OtherDigest;

        // Act
        var second = await AssociateAsync(Path.Combine(_root, "retry"));

        // Assert
        Assert.Equal(first.Document(), second.Document());
        Assert.Single(_copies);
    }

    [Fact]
    public async Task Associate_ReusedImage_RequiresManifestOfOriginalBuildToo()
    {
        // Arrange
        ReuseImageOfOlderBuild();

        // Act
        var association = await AssociateAsync(Output);

        // Assert
        Assert.Equal(TestData.Build, association.Build);
        Assert.Contains("/actions/runs/5000/attempts/1", _github.GitHub.Calls);
    }

    [Fact]
    public async Task Associate_ReusedImageWithoutOriginalManifest_CopiesNothing()
    {
        // Arrange
        ReuseImageOfOlderBuild();
        _github.Origin!.Artifacts.Clear();

        // Act / Assert
        await RefusesAsync("Reuse requires one retained producer manifest");
        Assert.Empty(_copies);
    }

    [Fact]
    public async Task Associate_MissingSourceImage_InspectsAndCopiesNothing()
    {
        // Arrange
        _tags.Remove(CommitTag);

        // Act / Assert
        await RefusesAsync("Verified source image missing; refusing rebuild");
        Assert.Equal(0, _inspections);
        Assert.Empty(_copies);
    }

    [Fact]
    public async Task Associate_ConflictingReleaseTag_IsNotOverwritten()
    {
        // Arrange
        _tags["v1.2.3"] = TestData.OtherDigest;

        // Act / Assert
        await RefusesAsync("Release image tag already differs");
        Assert.Equal(TestData.OtherDigest, _tags["v1.2.3"]);
    }

    [Theory]
    [InlineData("tag moved")]
    [InlineData("renamed")]
    [InlineData("draft")]
    [InlineData("off main")]
    [InlineData("no build")]
    [InlineData("workflow disabled")]
    [InlineData("default branch")]
    [InlineData("artifact missing")]
    [InlineData("artifact expired")]
    [InlineData("artifact checksum")]
    [InlineData("other digest")]
    [InlineData("other build attempt")]
    [InlineData("other gate attempt")]
    [InlineData("build rerun")]
    [InlineData("gate rerun")]
    [InlineData("newer build")]
    [InlineData("gate missing")]
    public async Task Associate_InvalidEvidence_CopiesNothing(string change)
    {
        // Arrange
        Change(change);

        // Act / Assert
        await RefusesAsync();
        Assert.Empty(_copies);
    }

    public static MatrixTheoryData<string, string> UnfinishedRuns =>
        new(["build", "gate"], ["failure", "cancelled", "skipped", "in_progress"]);

    [Theory]
    [MemberData(nameof(UnfinishedRuns))]
    public async Task Associate_NewestRunNotSuccessful_DoesNotFallBack(string subject, string state)
    {
        // Arrange
        var newest = Run(subject);
        _github.GitHub.Attempts[(long)newest["id"]!] = (JsonObject)newest.DeepClone();
        if (subject == "build")
            _github.GitHub.Builds.Insert(
                0,
                FakeGitHub.Run(TestData.Configuration.Build, new(4998, 1, 39))
            );
        else
            _github.GitHub.OlderGateRuns.Add(
                FakeGitHub.Run(TestData.Ci.Workflow, new(4999, 1, 39))
            );
        var running = state == "in_progress";
        newest["status"] = running ? state : "completed";
        newest["conclusion"] = running ? null : state;

        // Act / Assert
        await RefusesAsync();
        Assert.Empty(_copies);
    }

    [Theory]
    [InlineData("build rerun")]
    [InlineData("gate rerun")]
    [InlineData("newer build")]
    [InlineData("tag moved")]
    [InlineData("artifact missing")]
    [InlineData("artifact replaced")]
    [InlineData("source image")]
    public async Task Associate_ChangeDuringInspection_CopiesNothing(string change)
    {
        // Arrange
        _inspected = () => Change(change);

        // Act / Assert
        await RefusesAsync();
        Assert.Equal(1, _inspections);
        Assert.Empty(_copies);
    }

    [Theory]
    [InlineData("build rerun")]
    [InlineData("gate rerun")]
    [InlineData("newer build")]
    [InlineData("tag moved")]
    [InlineData("draft")]
    [InlineData("off main")]
    [InlineData("artifact missing")]
    [InlineData("artifact replaced")]
    [InlineData("release image")]
    [InlineData("source image")]
    [InlineData("digest")]
    public async Task Associate_ChangeAfterCopy_WritesNoRecord(string change)
    {
        // Arrange
        _copied = () => Change(change);

        // Act / Assert
        await RefusesAsync();
        Assert.Single(_copies);
    }

    [Fact]
    public async Task Associate_ExistingOutput_IsNotOverwritten()
    {
        // Arrange
        Directory.CreateDirectory(Output);

        // Act / Assert
        await Assert.ThrowsAsync<ProducerRefusal>(() => AssociateAsync(Output));
        Assert.Empty(Directory.GetFileSystemEntries(Output));
    }

    private void Change(string change)
    {
        var github = _github.GitHub;
        switch (change)
        {
            case "tag moved":
                _github.Target["sha"] = new string('c', 40);
                break;
            case "renamed":
                _github.Release["tag_name"] = "v1.2.4";
                break;
            case "draft":
                _github.Release["draft"] = true;
                break;
            case "off main":
                _github.Comparison["status"] = "diverged";
                break;
            case "no build":
                github.Builds.Clear();
                break;
            case "workflow disabled":
                github.Identities[3002]["state"] = "disabled_manually";
                break;
            case "default branch":
                github.Repository["default_branch"] = "trunk";
                break;
            case "artifact missing":
                github.Artifacts.Clear();
                break;
            case "artifact expired":
                github.Artifacts[0]["expired"] = true;
                break;
            case "artifact checksum":
                github.Artifacts[0]["digest"] = TestData.Digest;
                break;
            case "artifact replaced":
                github.Artifacts[0]["id"] = 6002;
                _github.Origin = github;
                break;
            case "other digest":
                _github.Retain(TestData.Build, new(5001, 1), TestData.OtherDigest);
                break;
            case "other build attempt":
                _github.Retain(TestData.Build with { Attempt = 2 }, new(5001, 1), TestData.Digest);
                break;
            case "other gate attempt":
                _github.Retain(TestData.Build, new(5001, 2), TestData.Digest);
                break;
            case "build rerun":
                github.Build["run_attempt"] = 2;
                break;
            case "gate rerun":
                github.Attempts[5001] = (JsonObject)github.Ci.DeepClone();
                github.Ci["run_attempt"] = 2;
                break;
            case "newer build":
                github.Attempts[5010] = FakeGitHub.Run(
                    TestData.Configuration.Build,
                    new(5010, 1, 43)
                );
                github.Builds.Add(github.Attempts[5010]);
                break;
            case "gate missing":
                github.Attempts[5001] = github.Ci;
                github.Gates.Clear();
                break;
            case "source image":
                _tags[CommitTag] = TestData.OtherDigest;
                break;
            case "release image":
                _tags["v1.2.3"] = TestData.OtherDigest;
                break;
            case "digest":
                _tags.Remove(TestData.Digest);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(change));
        }
    }

    private JsonObject Run(string subject) =>
        subject == "build" ? _github.GitHub.Build : _github.GitHub.Ci;

    private void ReuseImageOfOlderBuild()
    {
        _origin = TestData.Origin;
        _github.Origin = new();
        _github.Origin.RetainManifest();
        _github.Origin.Artifacts[0]["id"] = 6002;
    }

    private Task<byte[]> ReadAsync(string name) =>
        File.ReadAllBytesAsync(Path.Combine(Output, name), TestContext.Current.CancellationToken);

    private Task<ReleaseAssociation> AssociateAsync(string output) =>
        new ReleaseAssociator(
            TestData.Configuration,
            _release,
            _github,
            new Registry(this),
            new Images(this),
            new SimulatedTime()
        ).AssociateAsync(output, TestContext.Current.CancellationToken);

    private async Task RefusesAsync(string? message = null)
    {
        var refusal = await Assert.ThrowsAsync<ProducerRefusal>(() => AssociateAsync(Output));
        Assert.Equal(message ?? refusal.Message, refusal.Message);
        Assert.False(Path.Exists(Output));
    }

    private sealed class Registry(ReleaseAssociatorTests test) : IReleaseRegistry
    {
        public Task<string?> FindDigestAsync(
            string reference,
            CancellationToken cancellationToken
        ) => Task.FromResult(test._tags.GetValueOrDefault(reference));

        public Task AssociateAsync(string tag, string digest, CancellationToken cancellationToken)
        {
            ProducerRefusal.Unless(
                test._tags.GetValueOrDefault(tag, digest) == digest,
                "Release image tag already differs"
            );
            if (test._tags.TryAdd(tag, digest))
                test._copies.Add(tag);
            test._copied?.Invoke();
            return Task.CompletedTask;
        }
    }

    private sealed class Images(ReleaseAssociatorTests test) : IPublishedImages
    {
        public Task<RunTicket> InspectPublishedAsync(
            string reference,
            CancellationToken cancellationToken
        )
        {
            Assert.Equal($"{TestData.Configuration.Image}@{TestData.Digest}", reference);
            test._inspections++;
            test._inspected?.Invoke();
            return Task.FromResult(test._origin);
        }
    }
}

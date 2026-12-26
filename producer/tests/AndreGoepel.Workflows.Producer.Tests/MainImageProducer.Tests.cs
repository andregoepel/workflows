namespace AndreGoepel.Workflows.Producer.Tests;

public sealed class MainImageProducerTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("producer-").FullName;
    private readonly FakeGitHub _github = new();
    private readonly List<string> _events = [];
    private readonly Queue<Func<string?>> _lookups = [];
    private RunTicket _published = TestData.Origin;
    private Action? _built;
    private Action? _inspected;

    public MainImageProducerTests() => _github.RetainManifest();

    private string Output => Path.Combine(_root, "output");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task Produce_ConfirmedAbsence_BuildsRechecksAndPushesOnce()
    {
        // Arrange
        _published = TestData.Build;
        Lookups(null, null, TestData.Digest, TestData.Digest, TestData.Digest);

        // Act
        var digest = await ProduceAsync();

        // Assert
        Assert.Equal(TestData.Digest, digest);
        Assert.Equal(
            ["lookup", "build", "lookup", "push", "lookup", "inspect", "lookup", "lookup"],
            _events
        );
        Assert.Equal(
            DeploymentManifest.Write(
                TestData.Configuration,
                TestData.Build,
                new Dictionary<string, RunAttempt> { ["ci"] = new(5001, 1) },
                TestData.Digest
            ),
            await File.ReadAllBytesAsync(
                Path.Combine(Output, DeploymentManifest.FileName),
                TestContext.Current.CancellationToken
            )
        );
    }

    [Fact]
    public async Task Produce_ExistingProvenImage_NeitherBuildsNorPushes()
    {
        // Arrange
        Lookups(TestData.Digest, TestData.Digest, TestData.Digest);

        // Act
        await ProduceAsync();

        // Assert
        Assert.Equal(["lookup", "inspect", "lookup", "lookup"], _events);
        Assert.True(File.Exists(Path.Combine(Output, DeploymentManifest.FileName)));
    }

    [Fact]
    public async Task Produce_ExistingImageWithoutRetainedManifest_NeverRebuilds()
    {
        // Arrange
        _github.Artifacts.Clear();
        Lookups(TestData.Digest);

        // Act / Assert
        await RefusesAsync("Reuse requires one retained producer manifest");
        Assert.Equal(["lookup", "inspect"], _events);
    }

    [Fact]
    public async Task Produce_UnknownRegistryState_NeverBuilds()
    {
        // Arrange
        _lookups.Enqueue(() => throw new ProducerRefusal("401"));

        // Act / Assert
        await RefusesAsync("401");
        Assert.Equal(["lookup"], _events);
    }

    [Fact]
    public async Task Produce_PendingGate_LooksUpNothing()
    {
        // Arrange
        _github.Ci["status"] = "queued";
        _github.Ci["conclusion"] = null;

        // Act / Assert
        await RefusesAsync("Timed out waiting for mandatory gates");
        Assert.Empty(_events);
    }

    [Fact]
    public async Task Produce_GateRerunDuringBuild_BlocksPush()
    {
        // Arrange
        _built = () => _github.Ci["run_attempt"] = 2;
        Lookups((string?)null);

        // Act / Assert
        await RefusesAsync("Gate run or attempt changed");
        Assert.Equal(["lookup", "build"], _events);
    }

    [Fact]
    public async Task Produce_NewerBuildDuringBuild_BlocksPush()
    {
        // Arrange
        _built = () =>
            _github.Builds.Add(FakeGitHub.Run(TestData.Configuration.Build, new(5010, 1, 43)));
        Lookups((string?)null);

        // Act / Assert
        await RefusesAsync("Newer build superseded this run");
        Assert.Equal(["lookup", "build"], _events);
    }

    [Fact]
    public async Task Produce_TagAppearsDuringBuild_IsNotOverwritten()
    {
        // Arrange
        Lookups(null, TestData.Digest);

        // Act / Assert
        await RefusesAsync("Commit tag appeared during build; refusing overwrite");
        Assert.Equal(["lookup", "build", "lookup"], _events);
    }

    [Fact]
    public async Task Produce_PushedImageStaysAbsent_WritesNoManifest()
    {
        // Arrange
        Lookups(null, null, null);

        // Act / Assert
        await RefusesAsync("Published image is unavailable");
    }

    [Fact]
    public async Task Produce_PublishedImageOfAnotherRun_WritesNoManifest()
    {
        // Arrange
        Lookups(null, null, TestData.Digest);

        // Act / Assert
        await RefusesAsync("New image has wrong build identity");
    }

    [Fact]
    public async Task Produce_GateRerunAfterPull_WritesNoManifest()
    {
        // Arrange
        _github.Attempts[5001] = (System.Text.Json.Nodes.JsonObject)_github.Ci.DeepClone();
        _inspected = () => _github.Ci["run_attempt"] = 2;
        Lookups(TestData.Digest, TestData.Digest, TestData.Digest);

        // Act / Assert
        await RefusesAsync("Gate run or attempt changed");
        Assert.Equal(["lookup", "inspect", "lookup", "lookup"], _events);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Produce_MovedTagOrImage_WritesNoManifest(bool tagMoved)
    {
        // Arrange
        if (tagMoved)
            Lookups(TestData.Digest, TestData.OtherDigest);
        else
            Lookups(TestData.Digest, TestData.Digest, null);

        // Act / Assert
        await RefusesAsync("Commit tag or image changed");
    }

    [Fact]
    public async Task Produce_ExistingOutput_IsNotOverwritten()
    {
        // Arrange
        Directory.CreateDirectory(Output);
        Lookups(TestData.Digest, TestData.Digest, TestData.Digest);

        // Act
        var refusal = await Assert.ThrowsAsync<ProducerRefusal>(ProduceAsync);

        // Assert
        Assert.Equal("Manifest output already exists", refusal.Message);
        Assert.Empty(Directory.GetFileSystemEntries(Output));
    }

    private void Lookups(params string?[] digests)
    {
        foreach (var digest in digests)
            _lookups.Enqueue(() => digest);
    }

    private Task<string> ProduceAsync() =>
        new MainImageProducer(
            TestData.Configuration,
            TestData.Build,
            _github,
            new Registry(this),
            new Images(this),
            new SimulatedTime()
        ).ProduceAsync(_root, Output, TimeSpan.Zero, TestContext.Current.CancellationToken);

    private async Task RefusesAsync(string message)
    {
        var refusal = await Assert.ThrowsAsync<ProducerRefusal>(ProduceAsync);
        Assert.Equal(message, refusal.Message);
        Assert.False(Path.Exists(Output));
        Assert.Empty(_lookups);
    }

    private sealed class Registry(MainImageProducerTests test) : IImageRegistry
    {
        public Task<string?> FindDigestAsync(string reference, CancellationToken cancellationToken)
        {
            test._events.Add("lookup");
            return Task.FromResult(test._lookups.Dequeue()());
        }
    }

    private sealed class Images(MainImageProducerTests test) : IImageTool
    {
        public Task BuildAsync(string source, string tag, CancellationToken cancellationToken)
        {
            test._events.Add("build");
            test._built?.Invoke();
            return Task.CompletedTask;
        }

        public Task PushAsync(string tag, CancellationToken cancellationToken)
        {
            test._events.Add("push");
            return Task.CompletedTask;
        }

        public Task<RunTicket> InspectPublishedAsync(
            string reference,
            CancellationToken cancellationToken
        )
        {
            test._events.Add("inspect");
            test._inspected?.Invoke();
            return Task.FromResult(test._published);
        }
    }
}

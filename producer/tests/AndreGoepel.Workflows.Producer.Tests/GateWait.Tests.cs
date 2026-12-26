namespace AndreGoepel.Workflows.Producer.Tests;

public sealed class GateWaitTests
{
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(1201.8);

    [Fact]
    public async Task Run_PendingUntilDeadline_StaysInsideBudgetAndTimesOut()
    {
        // Arrange
        using var server = new PollingServer();

        // Act
        var refusal = await Assert.ThrowsAsync<ProducerRefusal>(() => server.WaitAsync());

        // Assert
        Assert.Equal("Timed out waiting for mandatory gates", refusal.Message);
        AssertElapsed(Deadline, server);
        Assert.InRange(server.Requests, 1, 400);
        Assert.True(server.Budget >= GatePolling.Reserve);
        Assert.Equal(1, server.RequestsFor(""));
        Assert.Equal(1, server.RequestsFor("/actions/workflows/3002"));
        for (var index = 0; index < 8; index++)
        {
            Assert.Equal(1, server.RequestsFor($"/actions/workflows/{3100 + index}"));
            Assert.True(server.RequestsFor($"/actions/runs/{5001 + 2 * index}") > 1);
        }
    }

    [Fact]
    public async Task Run_LateSuccess_LeavesBudgetForTwoUncachedRechecks()
    {
        // Arrange
        using var server = new PollingServer(completesAt: 1100);

        // Act
        var pinned = await server.WaitAsync();
        var waited = server.Requests;
        await server.RecheckTwiceAsync(pinned);

        // Assert
        Assert.Equal(56, server.Requests - waited);
        Assert.InRange(server.Requests, 1, 459);
        Assert.Equal(3, server.RequestsFor(""));
        Assert.Equal(3, server.RequestsFor("/actions/workflows/3100"));
    }

    [Fact]
    public async Task Run_SmallBudget_KeepsLastPollForDeadline()
    {
        // Arrange
        using var server = new PollingServer(budget: 150, completesAt: 60);

        // Act
        var pinned = await server.WaitAsync();

        // Assert
        Assert.Equal(46, server.Requests);
        Assert.True(server.Budget >= GatePolling.Reserve);
        AssertElapsed(Deadline, server);
        await server.RecheckTwiceAsync(pinned);
        Assert.Equal(102, server.Requests);
        Assert.Equal(48, server.Budget);
    }

    public static MatrixTheoryData<int, int> CompletionMatrix =>
        new([150, 200, 250, 1000], [0, 60, 650, 1000, 1199]);

    [Theory]
    [MemberData(nameof(CompletionMatrix))]
    public async Task Run_CompletionBeforeDeadline_IsObservedWithinBudget(
        int budget,
        int completesAt
    )
    {
        // Arrange
        using var server = new PollingServer(budget, completesAt);

        // Act
        var pinned = await server.WaitAsync();

        // Assert
        Assert.Equal(8, pinned.Count);
        Assert.InRange(
            server.Time.Elapsed,
            TimeSpan.FromSeconds(completesAt),
            Deadline + TimeSpan.FromMilliseconds(5)
        );
        Assert.True(server.Budget >= GatePolling.Reserve);
        var waited = server.Requests;
        await server.RecheckTwiceAsync(pinned);
        Assert.Equal(56, server.Requests - waited);
        Assert.InRange(server.Requests, 1, budget);
    }

    [Theory]
    [InlineData(150)]
    [InlineData(200)]
    [InlineData(250)]
    public async Task Run_PendingWithSmallBudget_TimesOutAtDeadline(int budget)
    {
        // Arrange
        using var server = new PollingServer(budget);

        // Act
        var refusal = await Assert.ThrowsAsync<ProducerRefusal>(() => server.WaitAsync());

        // Assert
        Assert.Equal("Timed out waiting for mandatory gates", refusal.Message);
        AssertElapsed(Deadline, server);
        Assert.True(server.Budget >= GatePolling.Reserve);
    }

    [Theory]
    [InlineData(10)]
    [InlineData(null)]
    public async Task Run_ShortLimit_PollsOnceMoreBeforeTimeout(int? completesAt)
    {
        // Arrange
        using var server = new PollingServer(150, completesAt);

        // Act
        var error = await Record.ExceptionAsync(() => server.WaitAsync(30));

        // Assert
        Assert.Equal(
            completesAt is null ? "Timed out waiting for mandatory gates" : null,
            error?.Message
        );
        Assert.Equal(46, server.Requests);
        AssertElapsed(TimeSpan.FromSeconds(31.8), server);
    }

    [Fact]
    public async Task Run_PartlyUsedBudget_SlowsPollsAndKeepsReserve()
    {
        // Arrange
        using var server = new PollingServer(budget: 200, completesAt: 850);

        // Act
        var pinned = await server.WaitAsync();
        var left = server.Budget;
        await server.RecheckTwiceAsync(pinned);

        // Assert
        Assert.True(left >= GatePolling.Reserve);
        Assert.InRange(server.Requests, 1, 199);
        Assert.True(server.Time.Elapsed < TimeSpan.FromSeconds(1200));
    }

    [Fact]
    public async Task Run_BudgetBelowReserve_StopsBeforeSpendingIt()
    {
        // Arrange
        using var server = new PollingServer(budget: 120);

        // Act
        var refusal = await Assert.ThrowsAsync<ProducerRefusal>(() => server.WaitAsync());

        // Assert
        Assert.Equal("Insufficient GitHub API budget for gate polling", refusal.Message);
        Assert.Equal(GatePolling.Reserve, server.Budget);
        Assert.Equal(24, server.Requests);
    }

    [Fact]
    public async Task Recheck_IdentityChangedWhileCached_IsDetected()
    {
        // Arrange
        using var server = new PollingServer(completesAt: 65);
        var pinned = await server.WaitAsync();
        server.GitHub.Identities[3100]["state"] = "disabled_manually";

        // Act
        var refusal = await Assert.ThrowsAsync<ProducerRefusal>(() =>
            server.RecheckTwiceAsync(pinned)
        );

        // Assert
        Assert.Equal("Workflow identity is not active", refusal.Message);
    }

    [Fact]
    public async Task Run_SuccessfulGateRerunWhileWaiting_IsDetected()
    {
        // Arrange
        using var server = new PollingServer { RerunAt = TimeSpan.FromSeconds(60) };

        // Act
        var refusal = await Assert.ThrowsAsync<ProducerRefusal>(() => server.WaitAsync());

        // Assert
        Assert.Equal("Gate run or attempt changed", refusal.Message);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Run_MissingOrRunningGateWithoutWait_TimesOut(bool missing)
    {
        // Arrange
        var github = new FakeGitHub();
        if (missing)
            github.Gates.Clear();
        else
            SetRunning(github);

        // Act
        var refusal = await Assert.ThrowsAsync<ProducerRefusal>(() =>
            WaitAsync(github, new SimulatedTime(), TimeSpan.Zero)
        );

        // Assert
        Assert.Equal("Timed out waiting for mandatory gates", refusal.Message);
    }

    [Theory]
    [InlineData(1, null)]
    [InlineData(2, "Gate run or attempt changed")]
    public async Task Run_GateFinishesDuringPause_AcceptsOnlySameAttempt(
        int attempt,
        string? refusal
    )
    {
        // Arrange
        var github = new FakeGitHub();
        SetRunning(github);
        var time = new SimulatedTime();
        time.Delayed += () =>
        {
            github.Ci["status"] = "completed";
            github.Ci["conclusion"] = "success";
            github.Ci["run_attempt"] = attempt;
        };

        // Act
        var error = await Record.ExceptionAsync(() => WaitAsync(github, time, GateWait.Limit));

        // Assert
        Assert.Equal(refusal, error?.Message);
        Assert.Equal(TimeSpan.FromMinutes(1), time.Elapsed);
    }

    private static void AssertElapsed(TimeSpan expected, PollingServer server) =>
        Assert.InRange(
            server.Time.Elapsed,
            expected - TimeSpan.FromMilliseconds(5),
            expected + TimeSpan.FromMilliseconds(5)
        );

    private static void SetRunning(FakeGitHub github)
    {
        github.Ci["status"] = "in_progress";
        github.Ci["conclusion"] = null;
    }

    private static Task WaitAsync(FakeGitHub github, SimulatedTime time, TimeSpan limit) =>
        new GateWait(
            github,
            TestData.Configuration,
            new(TestData.Configuration, TestData.Build),
            time
        ).RunAsync(limit, TestContext.Current.CancellationToken);
}

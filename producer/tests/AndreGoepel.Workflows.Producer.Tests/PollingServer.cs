using System.Net;

namespace AndreGoepel.Workflows.Producer.Tests;

/// <summary>Simulates the GitHub rate limit for eight gates; every request takes 100 simulated milliseconds.</summary>
internal sealed class PollingServer : HttpMessageHandler
{
    private const string Prefix = "/repos/example-org/atlas";
    private static readonly BuildConfiguration EightGates = TestData.Configuration with
    {
        Gates =
        [
            .. Enumerable
                .Range(0, 8)
                .Select(index => new MandatoryGate(
                    $"gate{index}",
                    new($".github/workflows/gate{index}.yml", 3100 + index)
                )),
        ],
    };

    private readonly TimeSpan? _completesAt;

    internal PollingServer(int budget = 1000, int? completesAt = null)
    {
        Budget = budget;
        _completesAt = completesAt is { } seconds ? TimeSpan.FromSeconds(seconds) : null;
        GitHub = new(EightGates);
        Api = new(new(new(this)), EightGates.Repository.Name, "test");
        History = new(EightGates, TestData.Build);
    }

    internal int Budget { get; private set; }
    internal SimulatedTime Time { get; } = new();
    internal FakeGitHub GitHub { get; }
    internal GitHubApi Api { get; }
    internal RunHistory History { get; }
    internal TimeSpan? RerunAt { get; init; }

    internal int Requests { get; private set; }

    internal int RequestsFor(string path) => GitHub.Calls.Count(call => call == path);

    internal Task<IReadOnlyDictionary<string, RunTicket>> WaitAsync(int seconds = 1200) =>
        new GateWait(Api, EightGates, History, Time).RunAsync(
            TimeSpan.FromSeconds(seconds),
            TestContext.Current.CancellationToken
        );

    internal async Task RecheckTwiceAsync(IReadOnlyDictionary<string, RunTicket> pinned)
    {
        await History.RecheckAsync(Api, pinned, TestContext.Current.CancellationToken);
        await History.RecheckAsync(Api, pinned, TestContext.Current.CancellationToken);
    }

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken
    )
    {
        Requests++;
        Time.Advance(TimeSpan.FromMilliseconds(100));
        var allowed = Budget > 0;
        if (allowed)
            Budget--;
        var response = new HttpResponseMessage(
            allowed ? HttpStatusCode.OK : HttpStatusCode.Forbidden
        );
        response.Headers.Add("x-ratelimit-remaining", $"{Budget}");
        if (allowed)
        {
            var pending = _completesAt is null || Time.Elapsed < _completesAt;
            GitHub.Gates["gate7"]["status"] = pending ? "in_progress" : "completed";
            GitHub.Gates["gate7"]["conclusion"] = pending ? null : "success";
            if (RerunAt <= Time.Elapsed)
                GitHub.Gates["gate0"]["run_attempt"] = 2;
            response.Content = new ByteArrayContent(
                GitHub.Respond(request.RequestUri!.PathAndQuery[Prefix.Length..])
            );
        }
        return Task.FromResult(response);
    }
}

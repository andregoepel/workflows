using System.Text.Json.Nodes;

namespace AndreGoepel.Workflows.Producer.Tests;

internal static class TestData
{
    internal static readonly string Commit = new('a', 40);
    internal static readonly string Digest = "sha256:" + new string('b', 64);
    internal static readonly string OtherDigest = "sha256:" + new string('c', 64);

    internal static readonly MandatoryGate Ci = new("ci", new(".github/workflows/ci.yml", 3001));
    internal static readonly MandatoryGate E2E = new("e2e", new(".github/workflows/e2e.yml", 3003));

    internal static readonly BuildConfiguration Configuration = new(
        "atlas",
        new("example-org/atlas", 1001),
        Commit,
        new(".github/workflows/build-main.yml", 3002),
        [Ci],
        "ghcr.io/example-org/atlas",
        "Dockerfile",
        "."
    );

    internal static readonly RunTicket Build = new(5002, 1, 42);
    internal static readonly RunTicket Origin = new(5000, 1, 41);

    internal static byte[] Fixture(string name) =>
        File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    internal static JsonObject ReleaseEvent(FakeRelease github) =>
        new()
        {
            ["action"] = "published",
            ["release"] = github.Release.DeepClone(),
            ["repository"] = FakeGitHub.Owner(),
        };

    internal static Dictionary<string, string?> ReleaseEnvironment(string eventPath)
    {
        var environment = Environment();
        environment["GITHUB_EVENT_NAME"] = "release";
        environment["GITHUB_REF"] = "refs/tags/v1.2.3";
        environment["GITHUB_EVENT_PATH"] = eventPath;
        return environment;
    }

    internal static Dictionary<string, string?> Environment() =>
        new()
        {
            ["GITHUB_EVENT_NAME"] = "push",
            ["GITHUB_REF"] = "refs/heads/main",
            ["GITHUB_SERVER_URL"] = "https://github.com",
            ["RUNNER_ENVIRONMENT"] = "github-hosted",
            ["INPUT_APP_ID"] = "atlas",
            ["INPUT_SOURCE_REPOSITORY"] = "example-org/atlas",
            ["INPUT_SOURCE_REPOSITORY_ID"] = "1001",
            ["GITHUB_SHA"] = Commit,
            ["INPUT_BUILD_WORKFLOW_PATH"] = ".github/workflows/build-main.yml",
            ["INPUT_BUILD_WORKFLOW_ID"] = "3002",
            ["INPUT_GATES"] = """{"ci":{"path":".github/workflows/ci.yml","id":3001}}""",
            ["INPUT_IMAGE"] = "ghcr.io/example-org/atlas",
            ["INPUT_DOCKERFILE"] = "Dockerfile",
            ["INPUT_CONTEXT"] = ".",
            ["GITHUB_REPOSITORY"] = "example-org/atlas",
            ["GITHUB_REPOSITORY_ID"] = "1001",
            ["GITHUB_RUN_ID"] = "5002",
            ["GITHUB_RUN_ATTEMPT"] = "1",
            ["GITHUB_RUN_NUMBER"] = "42",
        };
}

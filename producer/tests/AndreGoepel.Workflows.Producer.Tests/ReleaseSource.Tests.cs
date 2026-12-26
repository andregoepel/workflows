namespace AndreGoepel.Workflows.Producer.Tests;

public sealed class ReleaseSourceTests
{
    [Theory]
    [InlineData("v1.2.3", "ahead")]
    [InlineData("v2.0.0-rc.1+build.001", "identical")]
    public async Task Require_LightweightTagOnMain_IsAccepted(string tag, string status)
    {
        // Arrange
        var github = new FakeRelease(tag);
        github.Comparison["status"] = status;

        // Act
        var error = await Record.ExceptionAsync(() => RequireAsync(github, github.Published));

        // Assert
        Assert.Null(error);
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(8, true)]
    [InlineData(9, false)]
    public async Task Require_AnnotatedTagChain_IsBounded(int annotations, bool accepted)
    {
        // Arrange
        var github = new FakeRelease();
        for (var index = 0; index < annotations; index++)
        {
            github.Annotations[Identity(index)] = github.Target;
            github.Target = FakeRelease.Object("tag", Identity(index));
        }

        // Act
        var error = await Record.ExceptionAsync(() => RequireAsync(github, github.Published));

        // Assert
        Assert.Equal(
            accepted ? null : "Release tag moved or annotation chain exceeds limit",
            error?.Message
        );
    }

    [Fact]
    public async Task Require_TagLoop_Refuses()
    {
        // Arrange
        var github = new FakeRelease { Target = FakeRelease.Object("tag", Identity(1)) };
        github.Annotations[Identity(1)] = github.Target;

        // Act / Assert
        await Assert.ThrowsAsync<ProducerRefusal>(() => RequireAsync(github, github.Published));
    }

    [Theory]
    [InlineData("tree", 'a')]
    [InlineData("blob", 'a')]
    [InlineData("commit", 'c')]
    public async Task Require_OtherTagTarget_Refuses(string type, char commit)
    {
        // Arrange
        var github = new FakeRelease { Target = FakeRelease.Object(type, new(commit, 40)) };

        // Act / Assert
        await Assert.ThrowsAsync<ProducerRefusal>(() => RequireAsync(github, github.Published));
    }

    [Theory]
    [InlineData("tag", "../../releases/7001")]
    [InlineData("tag", "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    public async Task Require_InvalidAnnotationIdentity_IsNotRequested(string type, string identity)
    {
        // Arrange
        var github = new FakeRelease { Target = FakeRelease.Object(type, identity) };

        // Act
        var refusal = await Assert.ThrowsAsync<ProducerRefusal>(() =>
            RequireAsync(github, github.Published)
        );

        // Assert
        Assert.Equal("Invalid identity", refusal.Message);
    }

    [Theory]
    [InlineData("tag_name", "v1.2.4")]
    [InlineData("published_at", "2026-10-11T00:00:00Z")]
    [InlineData("draft", true)]
    [InlineData("prerelease", true)]
    [InlineData("id", 7002)]
    public async Task Require_ReleaseChangedAfterEvent_Refuses(string field, object value)
    {
        // Arrange
        var github = new FakeRelease();
        var published = github.Published;
        github.Release[field] = System.Text.Json.JsonSerializer.SerializeToNode(value);

        // Act / Assert
        await Assert.ThrowsAsync<ProducerRefusal>(() => RequireAsync(github, published));
    }

    [Theory]
    [InlineData("status", "diverged")]
    [InlineData("status", "behind")]
    [InlineData("base_commit", null)]
    [InlineData("merge_base_commit", null)]
    public async Task Require_CommitNotOnMain_Refuses(string field, string? status)
    {
        // Arrange
        var github = new FakeRelease();
        if (status is null)
            github.Comparison[field]!["sha"] = new string('c', 40);
        else
            github.Comparison[field] = status;

        // Act
        var refusal = await Assert.ThrowsAsync<ProducerRefusal>(() =>
            RequireAsync(github, github.Published)
        );

        // Assert
        Assert.Equal("Release commit is not on main", refusal.Message);
    }

    [Theory]
    [InlineData("/git/ref/tags/v1.2.3", "ref", "Tag ref mismatch")]
    [InlineData("/git/tags/", "sha", "Tag object mismatch")]
    public async Task Require_AnswerForAnotherObject_Refuses(
        string path,
        string field,
        string message
    )
    {
        // Arrange
        var github = new FakeRelease { Target = FakeRelease.Object("tag", Identity(1)) };
        github.Annotations[Identity(1)] = FakeRelease.Object("commit", TestData.Commit);
        var reader = new ChangedReader(github, path, field);

        // Act
        var refusal = await Assert.ThrowsAsync<ProducerRefusal>(() =>
            RequireAsync(reader, github.Published)
        );

        // Assert
        Assert.Equal(message, refusal.Message);
    }

    private static string Identity(int index) => $"{index + 1:x40}";

    private static Task RequireAsync(IGitHubReader github, PublishedRelease release) =>
        new ReleaseSource(github, TestData.Configuration).RequireAsync(
            release,
            TestContext.Current.CancellationToken
        );

    private sealed class ChangedReader(FakeRelease github, string prefix, string field)
        : IGitHubReader
    {
        public Task<System.Text.Json.JsonElement> ReadAsync(
            string path,
            CancellationToken cancellationToken
        )
        {
            var value = System.Text.Json.Nodes.JsonNode.Parse(github.Respond(path))!;
            if (path.StartsWith(prefix, StringComparison.Ordinal))
                value[field] = "refs/tags/v1.2.30";
            return Task.FromResult(FakeCommands.Parse(value));
        }
    }
}

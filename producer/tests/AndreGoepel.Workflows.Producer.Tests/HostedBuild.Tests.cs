namespace AndreGoepel.Workflows.Producer.Tests;

public sealed class HostedBuildTests
{
    [Fact]
    public void Read_HostedMainPush_ReturnsConfigurationAndRun()
    {
        // Arrange
        var environment = TestData.Environment();

        // Act
        var result = HostedBuild.Read(environment.GetValueOrDefault);

        // Assert
        Assert.Equal(TestData.Build, result.Run);
        Assert.Equal(TestData.Configuration.Gates, result.Configuration.Gates);
        Assert.Equal(
            TestData.Configuration,
            result.Configuration with
            {
                Gates = TestData.Configuration.Gates,
            }
        );
    }

    [Theory]
    [InlineData("GITHUB_EVENT_NAME", "workflow_run")]
    [InlineData("GITHUB_EVENT_NAME", "pull_request")]
    [InlineData("GITHUB_EVENT_NAME", "workflow_dispatch")]
    [InlineData("GITHUB_REF", "refs/tags/v1")]
    [InlineData("GITHUB_REF", "refs/heads/feature")]
    [InlineData("GITHUB_SERVER_URL", "https://github.example")]
    [InlineData("RUNNER_ENVIRONMENT", "self-hosted")]
    [InlineData("GITHUB_REPOSITORY_ID", "1002")]
    [InlineData("GITHUB_REPOSITORY", "fork/atlas")]
    [InlineData("GITHUB_RUN_ID", "0")]
    [InlineData("GITHUB_RUN_ATTEMPT", " 1")]
    [InlineData("GITHUB_RUN_NUMBER", "9007199254740992")]
    [InlineData("INPUT_BUILD_WORKFLOW_ID", "+3002")]
    [InlineData("INPUT_APP_ID", null)]
    [InlineData("INPUT_GATES", "[]")]
    [InlineData("INPUT_GATES", """{"ci":{"path":".github/workflows/ci.yml","id":true}}""")]
    [InlineData("INPUT_GATES", """{"ci":{"path":".github/workflows/ci.yml","id":"3001"}}""")]
    [InlineData(
        "INPUT_GATES",
        """{"ci":{"path":".github/workflows/ci.yml","id":3001,"optional":1}}"""
    )]
    public void Read_ForeignOrMalformedEnvironment_Refuses(string name, string? value)
    {
        // Arrange
        var environment = TestData.Environment();
        environment[name] = value;

        // Act / Assert
        Assert.Throws<ProducerRefusal>(() => HostedBuild.Read(environment.GetValueOrDefault));
    }
}

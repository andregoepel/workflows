namespace AndreGoepel.Workflows.Producer.Tests;

[Trait("Category", "Docker")]
public sealed class DockerBuildTests
{
    [Fact]
    public async Task Build_RealDocker_LoadsImageWithVerifiedLabels()
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        var commands = new CommandRunner(Environment.GetEnvironmentVariable);
        var source = Directory.CreateTempSubdirectory("producer-").FullName;
        await File.WriteAllTextAsync(
            Path.Combine(source, "Dockerfile"),
            "FROM scratch\nUSER 1654\n",
            token
        );
        var tag = "workflow-producer-test:" + Guid.NewGuid().ToString("N");

        // Act
        Exception? error;
        try
        {
            error = await Record.ExceptionAsync(() =>
                new DockerImageTool(commands, TestData.Configuration, TestData.Build).BuildAsync(
                    source,
                    tag,
                    token
                )
            );
        }
        finally
        {
            Directory.Delete(source, recursive: true);
            await commands.RunAsync("docker", ["image", "rm", tag], null, token);
        }

        // Assert
        Assert.Null(error);
    }
}

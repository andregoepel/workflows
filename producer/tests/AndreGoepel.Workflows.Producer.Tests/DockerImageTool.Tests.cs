using System.Text.Json.Nodes;

namespace AndreGoepel.Workflows.Producer.Tests;

public sealed class DockerImageToolTests : IDisposable
{
    private readonly string _source = Directory.CreateTempSubdirectory("producer-").FullName;
    private readonly FakeCommands _commands = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_source, recursive: true);

    [Fact]
    public async Task Build_ValidSource_UsesFixedPlatformAndSortedLabels()
    {
        // Arrange
        await WriteDockerfileAsync();

        // Act
        await Tool().BuildAsync(_source, "image:tag", Token);

        // Assert
        var labels = string.Join(
            ' ',
            ImageRecipe
                .Labels(TestData.Configuration, TestData.Build)
                .Select(label => $"--label {label.Key}={label.Value}")
        );
        Assert.Equal(
            [
                "docker buildx build --platform linux/amd64 --provenance=false --sbom=false --load "
                    + $"--file {Path.Combine(_source, "Dockerfile")} --tag image:tag {labels} {_source}",
                "docker image inspect image:tag",
            ],
            _commands.Calls
        );
    }

    [Fact]
    public async Task Build_ImageOfAnotherRun_Refuses()
    {
        // Arrange
        await WriteDockerfileAsync();
        _commands.Inspection = new JsonArray(FakeCommands.Image(TestData.Origin));

        // Act / Assert
        await Assert.ThrowsAsync<ProducerRefusal>(() =>
            Tool().BuildAsync(_source, "image:tag", Token)
        );
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("directory")]
    [InlineData("context")]
    public async Task Build_UnusablePath_StartsNoBuild(string variant)
    {
        // Arrange
        if (variant == "directory")
            Directory.CreateDirectory(Path.Combine(_source, "Dockerfile"));
        else if (variant == "context")
            await WriteDockerfileAsync();
        var configuration = TestData.Configuration with
        {
            Context = variant == "context" ? "Dockerfile" : ".",
        };

        // Act / Assert
        await Assert.ThrowsAsync<ProducerRefusal>(() =>
            Tool(configuration).BuildAsync(_source, "image:tag", Token)
        );
        Assert.Empty(_commands.Calls);
    }

    [Theory]
    [InlineData("Dockerfile")]
    [InlineData("nested")]
    [InlineData("dangling")]
    public async Task Build_LinkedPath_StartsNoBuild(string variant)
    {
        // Arrange
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Creating links needs extra rights here.");
        var outside = Directory.CreateTempSubdirectory("outside-").FullName;
        await File.WriteAllTextAsync(Path.Combine(outside, "Dockerfile"), "FROM scratch\n", Token);
        var dockerfile = "Dockerfile";
        if (variant == "nested")
        {
            Directory.CreateSymbolicLink(Path.Combine(_source, "linked"), outside);
            dockerfile = "linked/Dockerfile";
        }
        else
            File.CreateSymbolicLink(
                Path.Combine(_source, "Dockerfile"),
                Path.Combine(outside, variant == "dangling" ? "missing" : "Dockerfile")
            );

        // Act
        var refusal = await Assert.ThrowsAsync<ProducerRefusal>(() =>
            Tool(TestData.Configuration with { Dockerfile = dockerfile })
                .BuildAsync(_source, "image:tag", Token)
        );
        Directory.Delete(outside, recursive: true);

        // Assert
        Assert.Equal("Build path must not contain links", refusal.Message);
        Assert.Empty(_commands.Calls);
    }

    [Fact]
    public async Task InspectPublished_ExactReference_PullsAndReturnsOrigin()
    {
        // Arrange
        var reference = $"{TestData.Configuration.Image}@{TestData.Digest}";
        _commands.Inspection = new JsonArray(FakeCommands.Image(TestData.Origin));

        // Act
        var origin = await Tool().InspectPublishedAsync(reference, Token);

        // Assert
        Assert.Equal(TestData.Origin, origin);
        Assert.Equal(
            [
                $"docker pull --platform linux/amd64 {reference}",
                $"docker image inspect {reference}",
            ],
            _commands.Calls
        );
    }

    [Theory]
    [InlineData("digest")]
    [InlineData("none")]
    [InlineData("two")]
    [InlineData("object")]
    public async Task InspectPublished_OtherOrAmbiguousImage_Refuses(string variant)
    {
        // Arrange
        var image = FakeCommands.Image(TestData.Origin);
        _commands.Inspection = variant switch
        {
            "digest" => new JsonArray(FakeCommands.Image(TestData.Origin, TestData.OtherDigest)),
            "none" => new JsonArray(),
            "two" => new JsonArray(image, image.DeepClone()),
            _ => image,
        };

        // Act / Assert
        await Assert.ThrowsAsync<ProducerRefusal>(() =>
            Tool().InspectPublishedAsync($"{TestData.Configuration.Image}@{TestData.Digest}", Token)
        );
    }

    private DockerImageTool Tool(BuildConfiguration? configuration = null) =>
        new(_commands, configuration ?? TestData.Configuration, TestData.Build);

    private Task WriteDockerfileAsync() =>
        File.WriteAllTextAsync(Path.Combine(_source, "Dockerfile"), "FROM scratch\n", Token);
}

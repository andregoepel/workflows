namespace AndreGoepel.Workflows.Producer.Tests;

public sealed class BuildConfigurationTests
{
    [Fact]
    public void Validated_CompleteConfiguration_IsAccepted()
    {
        // Act
        var result = TestData.Configuration.Validated();

        // Assert
        Assert.Same(TestData.Configuration, result);
    }

    [Theory]
    [InlineData("main", "atlas", "ghcr.io/example-org/atlas", "Dockerfile", ".")]
    [InlineData(null, "atlas\nimage=evil", "ghcr.io/example-org/atlas", "Dockerfile", ".")]
    [InlineData(null, "atlas\n", "ghcr.io/example-org/atlas", "Dockerfile", ".")]
    [InlineData(null, "atlas", "ghcr.io/other/atlas", "Dockerfile", ".")]
    [InlineData(null, "atlas", "ghcr.io/example-org/Atlas", "Dockerfile", ".")]
    [InlineData(null, "atlas", "docker.io/example-org/atlas", "Dockerfile", ".")]
    [InlineData(null, "atlas", "ghcr.io/example-org/atlas:latest", "Dockerfile", ".")]
    [InlineData(null, "atlas", "ghcr.io/example-org/atlas", "../Dockerfile", ".")]
    [InlineData(null, "atlas", "ghcr.io/example-org/atlas", "./Dockerfile", ".")]
    [InlineData(null, "atlas", "ghcr.io/example-org/atlas", "/Dockerfile", ".")]
    [InlineData(null, "atlas", "ghcr.io/example-org/atlas", "Dockerfile\n--secret=x", ".")]
    [InlineData(null, "atlas", "ghcr.io/example-org/atlas", "--secret", ".")]
    [InlineData(null, "atlas", "ghcr.io/example-org/atlas", ".", ".")]
    [InlineData(null, "atlas", "ghcr.io/example-org/atlas", "src\\Dockerfile", ".")]
    [InlineData(
        null,
        "atlas",
        "ghcr.io/example-org/atlas",
        "Dockerfile",
        "https://example.com/context"
    )]
    [InlineData(null, "atlas", "ghcr.io/example-org/atlas", "Dockerfile", "src/..")]
    [InlineData(null, "atlas", "ghcr.io/example-org/atlas", "Dockerfile", "")]
    public void Validated_UnsafeValue_Refuses(
        string? commit,
        string app,
        string image,
        string dockerfile,
        string context
    )
    {
        // Arrange
        var configuration = TestData.Configuration with
        {
            Commit = commit ?? TestData.Commit,
            AppId = app,
            Image = image,
            Dockerfile = dockerfile,
            Context = context,
        };

        // Act / Assert
        Assert.Throws<ProducerRefusal>(configuration.Validated);
    }

    [Theory]
    [InlineData(512, true)]
    [InlineData(513, false)]
    public void Validated_PathLimit_IsExact(int length, bool accepted)
    {
        // Arrange
        var path = new string('d', length);

        // Act
        var dockerfile = Record.Exception(() =>
            (TestData.Configuration with { Dockerfile = path }).Validated()
        );
        var context = Record.Exception(() =>
            (TestData.Configuration with { Context = path }).Validated()
        );

        // Assert
        Assert.Equal((accepted, accepted), (dockerfile is null, context is null));
    }

    public static TheoryData<string> InvalidGates =>
        ["none", "nine", "own build", "same id", "same path", "bad path", "bad name", "zero id"];

    [Theory]
    [MemberData(nameof(InvalidGates))]
    public void Validated_InvalidGates_Refuses(string variant)
    {
        // Arrange
        var ci = TestData.Ci;
        MandatoryGate[] gates = variant switch
        {
            "none" => [],
            "nine" =>
            [
                .. Enumerable
                    .Range(1, 9)
                    .Select(index => new MandatoryGate(
                        $"gate{index}",
                        new($".github/workflows/gate{index}.yml", 4000 + index)
                    )),
            ],
            "own build" => [new("ci", TestData.Configuration.Build)],
            "same id" => [ci, new("e2e", ci.Workflow with { Path = ".github/workflows/e2e.yml" })],
            "same path" => [ci, new("e2e", ci.Workflow with { Id = 3003 })],
            "bad path" => [new("ci", new("ci.yml", 3001))],
            "bad name" => [ci with { Name = "CI" }],
            _ => [new("ci", ci.Workflow with { Id = 0 })],
        };

        // Act / Assert
        Assert.Throws<ProducerRefusal>(() =>
            (TestData.Configuration with { Gates = gates }).Validated()
        );
    }
}

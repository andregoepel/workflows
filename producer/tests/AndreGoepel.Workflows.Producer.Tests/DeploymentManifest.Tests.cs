namespace AndreGoepel.Workflows.Producer.Tests;

public sealed class DeploymentManifestTests
{
    [Fact]
    public void Write_OneGate_MatchesPythonBytes()
    {
        // Act
        var manifest = DeploymentManifest.Write(
            TestData.Configuration,
            TestData.Origin,
            new Dictionary<string, RunAttempt> { ["ci"] = new(5001, 1) },
            TestData.Digest
        );

        // Assert
        Assert.Equal(TestData.Fixture("python-manifest.json"), manifest);
    }

    [Fact]
    public void Write_UnsortedGates_MatchesSortedPythonBytes()
    {
        // Arrange
        var configuration = TestData.Configuration with { Gates = [TestData.E2E, TestData.Ci] };

        // Act
        var manifest = DeploymentManifest.Write(
            configuration,
            TestData.Build,
            new Dictionary<string, RunAttempt> { ["e2e"] = new(5003, 2), ["ci"] = new(5001, 1) },
            TestData.Digest
        );

        // Assert
        Assert.Equal(TestData.Fixture("python-manifest-two-gates.json"), manifest);
    }

    [Theory]
    [InlineData("latest")]
    [InlineData("sha256:abc")]
    public void Write_InvalidDigest_Refuses(string digest)
    {
        // Act / Assert
        Assert.Throws<ProducerRefusal>(() =>
            DeploymentManifest.Write(
                TestData.Configuration,
                TestData.Origin,
                new Dictionary<string, RunAttempt> { ["ci"] = new(5001, 1) },
                digest
            )
        );
    }
}

namespace AndreGoepel.Workflows.Producer.Tests;

public sealed class ReleaseAssociationTests
{
    [Fact]
    public void Document_PrereleaseWithBuildMetadata_MatchesPythonBytes()
    {
        // Act
        var document = Association().Document();

        // Assert
        Assert.Equal(TestData.Fixture("python-release-association.json"), document);
    }

    [Fact]
    public void Summary_PrereleaseWithBuildMetadata_MatchesPythonBytes()
    {
        // Act
        var summary = Association().Summary();

        // Assert
        Assert.Equal(TestData.Fixture("python-release-association.md"), summary);
    }

    private static ReleaseAssociation Association() =>
        new(
            TestData.Configuration,
            new FakeRelease("v2.0.0-rc.1+build.001").Published,
            TestData.Build,
            new(
                6001,
                "sha256:" + new string('d', 64),
                DeploymentManifest.Write(
                    TestData.Configuration,
                    TestData.Build,
                    new Dictionary<string, RunAttempt> { ["ci"] = new(5001, 1) },
                    TestData.Digest
                )
            ),
            TestData.Digest
        );
}

namespace AndreGoepel.Workflows.Producer.Tests;

public sealed class ReleaseVersionTests
{
    [Theory]
    [InlineData("v0.0.0", "v0.0.0", false)]
    [InlineData("v1.2.3", "v1.2.3", false)]
    [InlineData("v10.20.30", "v10.20.30", false)]
    [InlineData("v1.2.3-0", "v1.2.3-0", true)]
    [InlineData("v1.2.3--", "v1.2.3--", true)]
    [InlineData("v1.2.3-01a", "v1.2.3-01a", true)]
    [InlineData("v1.2.3-x-y.9+001", "v1.2.3-x-y.9_001", true)]
    [InlineData("v1.2.3+001", "v1.2.3_001", false)]
    [InlineData("v1.2.3+a-b", "v1.2.3_a-b", false)]
    public void Parse_SemanticVersion_MapsRegistryTagAndPrerelease(
        string tag,
        string registryTag,
        bool prerelease
    )
    {
        // Act
        var version = ReleaseVersion.Parse(tag);

        // Assert
        Assert.Equal(new(tag, prerelease), version);
        Assert.Equal(registryTag, version.RegistryTag);
    }

    [Theory]
    [InlineData("")]
    [InlineData("v")]
    [InlineData("1.2.3")]
    [InlineData("V1.2.3")]
    [InlineData("v01.2.3")]
    [InlineData("v1.02.3")]
    [InlineData("v1.2")]
    [InlineData("v1.2.3.4")]
    [InlineData("v1.2.3-01")]
    [InlineData("v1.2.3-a.01")]
    [InlineData("v1.2.3-")]
    [InlineData("v1.2.3+")]
    [InlineData("v1.2.3+x+y")]
    [InlineData("v1.2.3-a..b")]
    [InlineData("v1.2.3_x")]
    [InlineData("v1.2.3\n")]
    [InlineData("v1.2.3-ä")]
    [InlineData("v1.2.٣")]
    [InlineData("v1.2.3/../x")]
    public void Parse_OtherText_Refuses(string tag)
    {
        // Act / Assert
        Assert.Throws<ProducerRefusal>(() => ReleaseVersion.Parse(tag));
    }

    [Theory]
    [InlineData(128, true)]
    [InlineData(129, false)]
    [InlineData(10_000, false)]
    public void Parse_TagLength_IsBounded(int length, bool accepted)
    {
        // Arrange
        var tag = "v1.2.3-".PadRight(length, 'a');

        // Act
        var error = Record.Exception(() => ReleaseVersion.Parse(tag));

        // Assert
        Assert.Equal(accepted, error is null);
    }
}

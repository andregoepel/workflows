using System.Text.Json;
using System.Text.Json.Nodes;

namespace AndreGoepel.Workflows.Producer.Tests;

public sealed class PublishedReleaseTests
{
    [Fact]
    public void Read_PublishedPrerelease_KeepsIdentity()
    {
        // Arrange
        var release = new FakeRelease("v1.2.3-rc.1").Release;

        // Act
        var result = PublishedRelease.Read(JsonSerializer.SerializeToElement(release));

        // Assert
        Assert.Equal(new(7001, new("v1.2.3-rc.1", true), "2026-10-10T00:00:00Z"), result);
    }

    [Theory]
    [InlineData("id", "0")]
    [InlineData("id", "\"7001\"")]
    [InlineData("tag_name", "null")]
    [InlineData("draft", "true")]
    [InlineData("draft", "null")]
    [InlineData("prerelease", "true")]
    [InlineData("prerelease", "\"false\"")]
    [InlineData("published_at", "null")]
    [InlineData("published_at", "\"\"")]
    [InlineData("published_at", "\"2026-10-10\"")]
    public void Read_UnpublishedOrInconsistentRelease_Refuses(string field, string value)
    {
        // Arrange
        var release = new FakeRelease().Release;
        release[field] = JsonNode.Parse(value);

        // Act / Assert
        Assert.Throws<ProducerRefusal>(() =>
            PublishedRelease.Read(JsonSerializer.SerializeToElement(release))
        );
    }
}

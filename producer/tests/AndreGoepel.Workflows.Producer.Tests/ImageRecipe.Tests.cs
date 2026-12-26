using System.Text.Json;
using System.Text.Json.Nodes;

namespace AndreGoepel.Workflows.Producer.Tests;

public sealed class ImageRecipeTests
{
    [Fact]
    public void Labels_CompleteConfiguration_MatchesPythonLabels()
    {
        // Arrange
        var expected = JsonSerializer.Deserialize<Dictionary<string, string>>(
            TestData.Fixture("python-labels.json")
        )!;

        // Act
        var labels = ImageRecipe.Labels(TestData.Configuration, TestData.Build);

        // Assert
        Assert.Equal(
            expected.OrderBy(label => label.Key, StringComparer.Ordinal),
            labels.AsEnumerable()
        );
    }

    [Fact]
    public void ReadOrigin_MatchingImage_ReturnsRecordedBuild()
    {
        // Act
        var origin = ImageRecipe.ReadOrigin(
            FakeCommands.Parse(FakeCommands.Image(TestData.Origin)),
            TestData.Configuration
        );

        // Assert
        Assert.Equal(TestData.Origin, origin);
    }

    public static TheoryData<string> BoundLabels =>
        [.. ImageRecipe.Labels(TestData.Configuration, TestData.Origin).Keys];

    [Theory]
    [MemberData(nameof(BoundLabels))]
    public void ReadOrigin_MissingOrChangedLabel_Refuses(string label)
    {
        // Arrange
        var changed = FakeCommands.Image(TestData.Origin);
        changed["Config"]!["Labels"]![label] = "wrong";
        var missing = FakeCommands.Image(TestData.Origin);
        ((JsonObject)missing["Config"]!["Labels"]!).Remove(label);

        // Act / Assert
        foreach (var image in new[] { changed, missing })
            Assert.Throws<ProducerRefusal>(() =>
                ImageRecipe.ReadOrigin(FakeCommands.Parse(image), TestData.Configuration)
            );
    }

    [Theory]
    [InlineData("Os", "windows")]
    [InlineData("Architecture", "arm64")]
    public void ReadOrigin_OtherPlatform_Refuses(string field, string value)
    {
        // Arrange
        var image = FakeCommands.Image(TestData.Origin);
        image[field] = value;

        // Act / Assert
        Assert.Throws<ProducerRefusal>(() =>
            ImageRecipe.ReadOrigin(FakeCommands.Parse(image), TestData.Configuration)
        );
    }
}

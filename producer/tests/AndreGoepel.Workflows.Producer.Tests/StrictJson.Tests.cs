using System.Text;

namespace AndreGoepel.Workflows.Producer.Tests;

public sealed class StrictJsonTests
{
    [Theory]
    [InlineData("""{"ci":1,"ci":2}""")]
    [InlineData("""{"a":{"ci":1,"\u0063i":2}}""")]
    [InlineData("""{"id":NaN}""")]
    [InlineData("""{"id":1.0}""")]
    [InlineData("""{"id":[1e3]}""")]
    [InlineData("""{"id":1,}""")]
    [InlineData("""{"id":1} {}""")]
    [InlineData("""{"\ud800":1}""")]
    [InlineData("")]
    public void Parse_AmbiguousOrMalformedDocument_Refuses(string json)
    {
        // Act / Assert
        Assert.Throws<ProducerRefusal>(() => StrictJson.Parse(Encoding.UTF8.GetBytes(json)));
    }

    [Theory]
    [InlineData(StrictJson.DocumentLimit, true)]
    [InlineData(StrictJson.DocumentLimit + 1, false)]
    public void Parse_DocumentLimit_IsExact(int length, bool accepted)
    {
        // Arrange
        var raw = Encoding.UTF8.GetBytes("{}".PadRight(length));

        // Act
        var error = Record.Exception(() => StrictJson.Parse(raw));

        // Assert
        Assert.Equal(accepted, error is null);
    }

    [Theory]
    [InlineData("true")]
    [InlineData("\"7\"")]
    [InlineData("null")]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("9007199254740992")]
    [InlineData("99999999999999999999")]
    public void Number_CoercedOrOutOfRange_Refuses(string value)
    {
        // Arrange
        var document = StrictJson.Parse(Encoding.UTF8.GetBytes($$"""{"id":{{value}}}"""));

        // Act / Assert
        Assert.Throws<ProducerRefusal>(() => document.Number("id"));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("0")]
    [InlineData("\"true\"")]
    public void Flag_OtherType_Refuses(string value)
    {
        // Arrange
        var document = StrictJson.Parse(Encoding.UTF8.GetBytes($$"""{"enabled":{{value}}}"""));

        // Act / Assert
        Assert.Throws<ProducerRefusal>(() => document.Flag("enabled"));
    }

    [Theory]
    [InlineData("""{"path":"x"}""")]
    [InlineData("""{"path":"x","id":1,"extra":1}""")]
    [InlineData("""{"path":"x","ID":1}""")]
    [InlineData("[]")]
    public void RequireFields_DifferentFieldSet_Refuses(string json)
    {
        // Arrange
        var document = StrictJson.Parse(Encoding.UTF8.GetBytes(json));

        // Act / Assert
        Assert.Throws<ProducerRefusal>(() => document.RequireFields("path", "id"));
    }

    [Fact]
    public void Text_LoneSurrogate_Refuses()
    {
        // Arrange
        var document = StrictJson.Parse(Encoding.UTF8.GetBytes("""{"path":"\ud800"}"""));

        // Act / Assert
        Assert.Throws<ProducerRefusal>(() => document.Text("path"));
    }
}

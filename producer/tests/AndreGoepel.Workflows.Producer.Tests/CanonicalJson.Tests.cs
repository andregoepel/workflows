namespace AndreGoepel.Workflows.Producer.Tests;

public sealed class CanonicalJsonTests
{
    [Theory]
    [InlineData(StrictJson.DocumentLimit, true)]
    [InlineData(StrictJson.DocumentLimit + 1, false)]
    public void Write_DocumentLimit_IsExact(int length, bool accepted)
    {
        // Arrange
        var overhead = Write("").Length;
        byte[]? document = null;

        // Act
        var error = Record.Exception(() => document = Write(new('x', length - overhead)));

        // Assert
        Assert.Equal(accepted ? length : null, document?.Length);
        Assert.Equal(accepted ? null : "Manifest exceeds 64 KiB", error?.Message);
    }

    private static byte[] Write(string value) =>
        CanonicalJson.Write(json => json.WriteString("value", value));
}

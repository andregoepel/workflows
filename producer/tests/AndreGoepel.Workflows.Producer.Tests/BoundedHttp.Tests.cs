using System.Net;
using System.Net.Sockets;
using System.Text;

namespace AndreGoepel.Workflows.Producer.Tests;

public sealed class BoundedHttpTests
{
    [Theory]
    [InlineData(StrictJson.ResponseLimit, true)]
    [InlineData(StrictJson.ResponseLimit + 1, false)]
    public async Task Get_ResponseLimit_IsExact(int length, bool accepted)
    {
        // Arrange
        using var handler = new StubHandler((200, [], new byte[length]));

        // Act
        var error = await Record.ExceptionAsync(() => GetAsync(new(handler), "https://a.test/"));

        // Assert
        Assert.Equal(accepted ? null : "HTTP response exceeds limit", error?.Message);
    }

    [Fact]
    public async Task Get_RealRedirect_IsReturnedWithoutSecondRequest()
    {
        // Arrange
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var address = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/";
        var server = ServeRedirectAsync(listener, address + "followed");
        using var client = BoundedHttp.CreateClient();

        // Act
        var reply = await GetAsync(client, address);
        await server;

        // Assert
        Assert.Equal(302, reply.Status);
        Assert.Equal(address + "followed", reply.Header("location"));
        Assert.False(listener.Pending());
    }

    private static async Task ServeRedirectAsync(TcpListener listener, string location)
    {
        using var connection = await listener.AcceptTcpClientAsync(
            TestContext.Current.CancellationToken
        );
        await using var stream = connection.GetStream();
        using var reader = new StreamReader(stream, leaveOpen: true);
        while (await reader.ReadLineAsync(TestContext.Current.CancellationToken) is { Length: > 0 })
        { }
        await stream.WriteAsync(
            Encoding.ASCII.GetBytes(
                $"HTTP/1.1 302 Found\r\nLocation: {location}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"
            ),
            TestContext.Current.CancellationToken
        );
    }

    private static Task<HttpReply> GetAsync(HttpClient client, string address) =>
        new BoundedHttp(client).GetAsync(
            new(address),
            new Dictionary<string, string>(),
            TestContext.Current.CancellationToken
        );
}

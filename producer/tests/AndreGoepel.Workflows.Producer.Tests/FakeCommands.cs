using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AndreGoepel.Workflows.Producer.Tests;

/// <summary>Records Docker and Git calls and returns prepared inspection results.</summary>
internal sealed class FakeCommands : ICommandRunner
{
    internal List<string> Calls { get; } = [];
    internal string Head { get; set; } = TestData.Commit + "\n";
    internal JsonNode Inspection { get; set; } = new JsonArray(Image(TestData.Build));
    internal Action<string>? Executed { get; set; }

    public Task RunAsync(
        string command,
        IReadOnlyList<string> arguments,
        string? directory,
        CancellationToken cancellationToken
    )
    {
        Record(command, arguments);
        return Task.CompletedTask;
    }

    public Task<byte[]> CaptureAsync(
        string command,
        IReadOnlyList<string> arguments,
        string? directory,
        CancellationToken cancellationToken
    )
    {
        Record(command, arguments);
        return Task.FromResult(
            Encoding.UTF8.GetBytes(command == "git" ? Head : Inspection.ToJsonString())
        );
    }

    internal static JsonObject Image(RunTicket build, string? digest = null) =>
        new()
        {
            ["Os"] = "linux",
            ["Architecture"] = "amd64",
            ["RepoDigests"] = new JsonArray(
                $"{TestData.Configuration.Image}@{digest ?? TestData.Digest}"
            ),
            ["Config"] = new JsonObject
            {
                ["Labels"] = JsonSerializer.SerializeToNode(
                    ImageRecipe.Labels(TestData.Configuration, build)
                ),
            },
        };

    internal static JsonElement Parse(JsonNode value) =>
        StrictJson.Parse(Encoding.UTF8.GetBytes(value.ToJsonString()));

    private void Record(string command, IReadOnlyList<string> arguments)
    {
        var call = string.Join(' ', [command, .. arguments]);
        Calls.Add(call);
        Executed?.Invoke(call);
    }
}

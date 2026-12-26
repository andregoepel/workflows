using System.Text.Json;

namespace AndreGoepel.Workflows.Producer;

/// <summary>Builds one linux/amd64 image and proves source, recipe and digest through Docker inspection.</summary>
internal sealed class DockerImageTool(
    ICommandRunner commands,
    BuildConfiguration configuration,
    RunTicket build
) : IImageTool
{
    private const string Docker = "docker";
    private const string Platform = "linux/amd64";

    public async Task BuildAsync(string source, string tag, CancellationToken cancellationToken)
    {
        var context = SourcePath.Resolve(source, configuration.Context);
        var dockerfile = SourcePath.Resolve(source, configuration.Dockerfile);
        ProducerRefusal.Unless(
            Directory.Exists(context) && File.Exists(dockerfile),
            "Build path is missing from the source checkout"
        );
        await commands.RunAsync(
            Docker,
            BuildArguments(context, dockerfile, tag),
            source,
            cancellationToken
        );
        var origin = ImageRecipe.ReadOrigin(
            await InspectAsync(tag, cancellationToken),
            configuration
        );
        ProducerRefusal.Unless(origin == build, "New image has wrong build identity");
    }

    public Task PushAsync(string tag, CancellationToken cancellationToken) =>
        commands.RunAsync(Docker, ["push", tag], null, cancellationToken);

    public async Task<RunTicket> InspectPublishedAsync(
        string reference,
        CancellationToken cancellationToken
    )
    {
        await commands.RunAsync(
            Docker,
            ["pull", "--platform", Platform, reference],
            null,
            cancellationToken
        );
        var image = await InspectAsync(reference, cancellationToken);
        ProducerRefusal.Unless(
            image
                .Items("RepoDigests")
                .Any(item => item.ValueKind == JsonValueKind.String && item.ValueEquals(reference)),
            "Pulled image digest mismatch"
        );
        return ImageRecipe.ReadOrigin(image, configuration);
    }

    private string[] BuildArguments(string context, string dockerfile, string tag) =>
        [
            "buildx",
            "build",
            "--platform",
            Platform,
            "--provenance=false",
            "--sbom=false",
            "--load",
            "--file",
            dockerfile,
            "--tag",
            tag,
            .. ImageRecipe
                .Labels(configuration, build)
                .SelectMany(label => new[] { "--label", $"{label.Key}={label.Value}" }),
            context,
        ];

    private async Task<JsonElement> InspectAsync(
        string reference,
        CancellationToken cancellationToken
    )
    {
        var images = StrictJson.Parse(
            await commands.CaptureAsync(
                Docker,
                ["image", "inspect", reference],
                null,
                cancellationToken
            ),
            StrictJson.ResponseLimit
        );
        ProducerRefusal.Unless(
            images.ValueKind == JsonValueKind.Array && images.GetArrayLength() == 1,
            "Ambiguous image inspection"
        );
        return images[0];
    }
}

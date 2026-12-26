using System.Text.Json;

namespace AndreGoepel.Workflows.Producer;

/// <summary>Proves source, recipe and digest of an image through Docker without building or pushing.</summary>
internal sealed class DockerImageInspector(
    ICommandRunner commands,
    BuildConfiguration configuration
) : IPublishedImages
{
    internal const string Docker = "docker";
    internal const string Platform = "linux/amd64";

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

    internal async Task<RunTicket> ReadLocalOriginAsync(
        string tag,
        CancellationToken cancellationToken
    ) => ImageRecipe.ReadOrigin(await InspectAsync(tag, cancellationToken), configuration);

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

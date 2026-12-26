namespace AndreGoepel.Workflows.Producer;

/// <summary>Builds one linux/amd64 image and proves source, recipe and digest through Docker inspection.</summary>
internal sealed class DockerImageTool(
    ICommandRunner commands,
    BuildConfiguration configuration,
    RunTicket build
) : IImageTool
{
    private readonly DockerImageInspector _inspector = new(commands, configuration);

    public async Task BuildAsync(string source, string tag, CancellationToken cancellationToken)
    {
        var context = SourcePath.Resolve(source, configuration.Context);
        var dockerfile = SourcePath.Resolve(source, configuration.Dockerfile);
        ProducerRefusal.Unless(
            Directory.Exists(context) && File.Exists(dockerfile),
            "Build path is missing from the source checkout"
        );
        await commands.RunAsync(
            DockerImageInspector.Docker,
            BuildArguments(context, dockerfile, tag),
            source,
            cancellationToken
        );
        var origin = await _inspector.ReadLocalOriginAsync(tag, cancellationToken);
        ProducerRefusal.Unless(origin == build, "New image has wrong build identity");
    }

    public Task PushAsync(string tag, CancellationToken cancellationToken) =>
        commands.RunAsync(DockerImageInspector.Docker, ["push", tag], null, cancellationToken);

    public Task<RunTicket> InspectPublishedAsync(
        string reference,
        CancellationToken cancellationToken
    ) => _inspector.InspectPublishedAsync(reference, cancellationToken);

    private string[] BuildArguments(string context, string dockerfile, string tag) =>
        [
            "buildx",
            "build",
            "--platform",
            DockerImageInspector.Platform,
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
}

namespace AndreGoepel.Workflows.Producer;

/// <summary>Builds or reuses the commit image and emits its manifest only after an independent final recheck.</summary>
internal sealed class MainImageProducer(
    BuildConfiguration configuration,
    RunTicket build,
    IGitHubApi github,
    IImageRegistry registry,
    IImageTool images,
    TimeProvider time
)
{
    private readonly RunHistory _history = new(configuration, build);
    private readonly string _tag = "verified-v2-" + configuration.Commit;

    internal async Task<string> ProduceAsync(
        string source,
        string output,
        TimeSpan waitLimit,
        CancellationToken cancellationToken
    )
    {
        var gates = await new GateWait(github, configuration, _history, time).RunAsync(
            waitLimit,
            cancellationToken
        );
        var existing = await registry.FindDigestAsync(_tag, cancellationToken);
        var digest = existing ?? await PublishAsync(source, gates, cancellationToken);
        await RequireImageAsync(digest, reused: existing is not null, cancellationToken);
        ProducerRefusal.Unless(
            await registry.FindDigestAsync(_tag, cancellationToken) == digest
                && await registry.FindDigestAsync(digest, cancellationToken) == digest,
            "Commit tag or image changed"
        );
        await _history.RecheckAsync(github, gates, cancellationToken);
        await WriteManifestAsync(output, gates, digest, cancellationToken);
        return digest;
    }

    private async Task<string> PublishAsync(
        string source,
        IReadOnlyDictionary<string, RunTicket> gates,
        CancellationToken cancellationToken
    )
    {
        var target = $"{configuration.Image}:{_tag}";
        await images.BuildAsync(source, target, cancellationToken);
        await _history.RecheckAsync(github, gates, cancellationToken);
        ProducerRefusal.Unless(
            await registry.FindDigestAsync(_tag, cancellationToken) is null,
            "Commit tag appeared during build; refusing overwrite"
        );
        await images.PushAsync(target, cancellationToken);
        return await registry.FindDigestAsync(_tag, cancellationToken)
            ?? throw new ProducerRefusal("Published image is unavailable");
    }

    private async Task RequireImageAsync(
        string digest,
        bool reused,
        CancellationToken cancellationToken
    )
    {
        var origin = await images.InspectPublishedAsync(
            $"{configuration.Image}@{digest}",
            cancellationToken
        );
        if (reused)
            await new ReuseEvidence(github, configuration, time).RequireAsync(
                digest,
                origin,
                cancellationToken
            );
        else
            ProducerRefusal.Unless(origin == build, "New image has wrong build identity");
    }

    private async Task WriteManifestAsync(
        string output,
        IReadOnlyDictionary<string, RunTicket> gates,
        string digest,
        CancellationToken cancellationToken
    )
    {
        var manifest = DeploymentManifest.Write(
            configuration,
            build,
            gates.ToDictionary(gate => gate.Key, gate => gate.Value.Selected),
            digest
        );
        ProducerRefusal.Unless(!Path.Exists(output), "Manifest output already exists");
        Directory.CreateDirectory(output);
        await File.WriteAllBytesAsync(
            Path.Combine(output, DeploymentManifest.FileName),
            manifest,
            cancellationToken
        );
    }
}

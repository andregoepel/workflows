namespace AndreGoepel.Workflows.Producer;

/// <summary>Points a release tag to the existing verified image and records it only after a full recheck.</summary>
internal sealed class ReleaseAssociator(
    BuildConfiguration configuration,
    PublishedRelease release,
    IGitHubApi github,
    IReleaseRegistry registry,
    IPublishedImages images,
    TimeProvider time
)
{
    private readonly ReleaseSource _source = new(github, configuration);
    private readonly RunLookup _runs = new(configuration);
    private readonly ReuseEvidence _evidence = new(github, configuration, time);
    private readonly string _commitTag = configuration.CommitTag;

    internal async Task<ReleaseAssociation> AssociateAsync(
        string output,
        CancellationToken cancellationToken
    )
    {
        await _source.RequireAsync(release, cancellationToken);
        var build = await _runs.RequireSuccessfulBuildAsync(github, cancellationToken);
        var digest = await registry.FindDigestAsync(_commitTag, cancellationToken)
            ?? throw new ProducerRefusal("Verified source image missing; refusing rebuild");
        var manifest = await _evidence.RequireAsync(digest, build, cancellationToken);
        await RequireOriginAsync(digest, build, cancellationToken);
        var association = new ReleaseAssociation(configuration, release, build, manifest, digest);

        await RecheckAsync(association, cancellationToken);
        ProducerRefusal.Unless(
            await registry.FindDigestAsync(_commitTag, cancellationToken) == digest,
            "Source image tag changed"
        );
        await registry.AssociateAsync(release.Version.RegistryTag, digest, cancellationToken);
        foreach (var reference in new[] { _commitTag, release.Version.RegistryTag, digest })
            ProducerRefusal.Unless(
                await registry.FindDigestAsync(reference, cancellationToken) == digest,
                "Image association changed"
            );
        await RecheckAsync(association, cancellationToken);
        await WriteAsync(association, output, cancellationToken);
        return association;
    }

    private async Task RequireOriginAsync(
        string digest,
        RunTicket build,
        CancellationToken cancellationToken
    )
    {
        var origin = await images.InspectPublishedAsync(
            $"{configuration.Image}@{digest}",
            cancellationToken
        );
        if (origin != build)
            await _evidence.RequireAsync(digest, origin, cancellationToken);
    }

    private async Task RecheckAsync(
        ReleaseAssociation association,
        CancellationToken cancellationToken
    )
    {
        await _source.RequireAsync(release, cancellationToken);
        ProducerRefusal.Unless(
            await _runs.RequireSuccessfulBuildAsync(github, cancellationToken) == association.Build,
            "Build run or attempt changed"
        );
        var gates = new Dictionary<string, RunTicket>();
        ProducerRefusal.Unless(
            await new RunHistory(configuration, association.Build).ObserveGatesAsync(
                github,
                gates,
                cancellationToken
            ),
            "Mandatory gates are not complete"
        );
        var expected = DeploymentManifest.Write(
            configuration,
            association.Build,
            gates.ToDictionary(gate => gate.Key, gate => gate.Value.Selected),
            association.Digest
        );
        ProducerRefusal.Unless(
            association.Manifest.Document.AsSpan().SequenceEqual(expected),
            "Current attempts differ from build manifest"
        );
        var retained = await _evidence.RequireAsync(
            association.Digest,
            association.Build,
            cancellationToken
        );
        ProducerRefusal.Unless(
            retained.IsSameAs(association.Manifest),
            "Build artifact changed during association"
        );
    }

    private static async Task WriteAsync(
        ReleaseAssociation association,
        string output,
        CancellationToken cancellationToken
    )
    {
        OutputDirectory.Create(output);
        await File.WriteAllBytesAsync(
            Path.Combine(output, ReleaseAssociation.DocumentName),
            association.Document(),
            cancellationToken
        );
        await File.WriteAllBytesAsync(
            Path.Combine(output, ReleaseAssociation.SummaryName),
            association.Summary(),
            cancellationToken
        );
    }
}

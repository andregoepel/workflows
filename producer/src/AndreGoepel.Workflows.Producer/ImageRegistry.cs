using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AndreGoepel.Workflows.Producer;

/// <summary>Resolves GHCR references by their manifest bytes and copies those bytes to release tags.</summary>
internal sealed class ImageRegistry(BoundedHttp http, string image, string actor, string token)
    : IReleaseRegistry
{
    private const string OciManifest = "application/vnd.oci.image.manifest.v1+json";
    private const string DockerManifest = "application/vnd.docker.distribution.manifest.v2+json";

    private readonly string _name = image["ghcr.io/".Length..];

    public async Task<string?> FindDigestAsync(
        string reference,
        CancellationToken cancellationToken
    ) => (await FindManifestAsync(reference, cancellationToken))?.Digest;

    public async Task AssociateAsync(string tag, string digest, CancellationToken cancellationToken)
    {
        var source = await FindManifestAsync(digest, cancellationToken)
            ?? throw new ProducerRefusal("Source image missing");
        var existing = await FindDigestAsync(tag, cancellationToken);
        ProducerRefusal.Unless(
            existing is null || existing == digest,
            "Release image tag already differs"
        );
        if (existing is not null)
            return;
        var reply = await http.PutAsync(
            Address(tag),
            await AuthenticateAsync("pull,push", cancellationToken),
            source.MediaType,
            source.Body,
            cancellationToken
        );
        ProducerRefusal.Unless(
            reply.Status == 201 && reply.Header("Docker-Content-Digest") == digest,
            "Registry did not confirm the exact release digest"
        );
        ProducerRefusal.Unless(
            await FindDigestAsync(tag, cancellationToken) == digest,
            "Release image tag changed after copy"
        );
    }

    private Uri Address(string reference) =>
        new($"https://ghcr.io/v2/{_name}/manifests/{reference}");

    private async Task<RegistryManifest?> FindManifestAsync(
        string reference,
        CancellationToken cancellationToken
    )
    {
        var reply = await http.GetAsync(
            Address(reference),
            await AuthenticateAsync("pull", cancellationToken),
            cancellationToken
        );
        if (reply.Status == 404)
        {
            RequireConfirmedAbsence(reply.Body);
            return null;
        }
        ProducerRefusal.Unless(
            reply.Status == 200,
            string.Create(
                CultureInfo.InvariantCulture,
                $"Registry lookup failed (status {reply.Status}); refusing rebuild"
            )
        );
        var mediaType = ReadMediaType(StrictJson.Parse(reply.Body, StrictJson.ResponseLimit));
        var digest = "sha256:" + Convert.ToHexStringLower(SHA256.HashData(reply.Body));
        ProducerRefusal.Unless(
            reply.Header("Docker-Content-Digest") == digest,
            "Registry manifest digest mismatch"
        );
        ProducerRefusal.Unless(
            !reference.StartsWith("sha256:", StringComparison.Ordinal) || reference == digest,
            "Registry returned another digest"
        );
        return new(digest, mediaType, reply.Body);
    }

    // Waits and builds can outlive a pull token, so every lookup authenticates again.
    private async Task<IReadOnlyDictionary<string, string>> AuthenticateAsync(
        string actions,
        CancellationToken cancellationToken
    )
    {
        var credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{actor}:{token}"));
        var scope = Uri.EscapeDataString($"repository:{_name}:{actions}");
        var reply = await http.GetAsync(
            new($"https://ghcr.io/token?service=ghcr.io&scope={scope}"),
            new Dictionary<string, string> { ["Authorization"] = "Basic " + credentials },
            cancellationToken
        );
        ProducerRefusal.Unless(reply.Status == 200, "Registry authentication failed");
        var bearer = StrictJson.Parse(reply.Body).Text("token");
        ProducerRefusal.Unless(
            bearer.Length is > 0 and <= 16384
                && bearer.All(character => character is >= '!' and <= '~'),
            "Invalid registry token"
        );
        return new Dictionary<string, string>
        {
            ["Authorization"] = "Bearer " + bearer,
            ["Accept"] = $"{OciManifest}, {DockerManifest}",
        };
    }

    private static void RequireConfirmedAbsence(byte[] body)
    {
        var errors = StrictJson.Parse(body).Items("errors");
        ProducerRefusal.Unless(
            errors.Count > 0
                && errors.All(error => error.Text("code") is "MANIFEST_UNKNOWN" or "NAME_UNKNOWN"),
            "Ambiguous registry absence"
        );
    }

    private static string ReadMediaType(JsonElement manifest)
    {
        var mediaType = manifest.Text("mediaType");
        ProducerRefusal.Unless(
            manifest.Count("schemaVersion") == 2
                && (mediaType is OciManifest or DockerManifest)
                && !manifest.TryGetProperty("manifests", out _),
            "Expected one image manifest, not an index"
        );
        return mediaType;
    }
}

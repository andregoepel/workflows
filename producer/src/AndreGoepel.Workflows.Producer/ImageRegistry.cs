using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AndreGoepel.Workflows.Producer;

/// <summary>Resolves GHCR references to digests computed from the manifest bytes themselves.</summary>
internal sealed class ImageRegistry(BoundedHttp http, string image, string actor, string token)
    : IImageRegistry
{
    private const string OciManifest = "application/vnd.oci.image.manifest.v1+json";
    private const string DockerManifest = "application/vnd.docker.distribution.manifest.v2+json";

    private readonly string _name = image["ghcr.io/".Length..];

    public async Task<string?> FindDigestAsync(
        string reference,
        CancellationToken cancellationToken
    )
    {
        var reply = await http.GetAsync(
            new($"https://ghcr.io/v2/{_name}/manifests/{reference}"),
            await AuthenticateAsync(cancellationToken),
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
        RequireSingleManifest(StrictJson.Parse(reply.Body, StrictJson.ResponseLimit));
        var digest = "sha256:" + Convert.ToHexStringLower(SHA256.HashData(reply.Body));
        ProducerRefusal.Unless(
            reply.Header("Docker-Content-Digest") == digest,
            "Registry manifest digest mismatch"
        );
        ProducerRefusal.Unless(
            !reference.StartsWith("sha256:", StringComparison.Ordinal) || reference == digest,
            "Registry returned another digest"
        );
        return digest;
    }

    // Waits and builds can outlive a pull token, so every lookup authenticates again.
    private async Task<IReadOnlyDictionary<string, string>> AuthenticateAsync(
        CancellationToken cancellationToken
    )
    {
        var credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{actor}:{token}"));
        var scope = Uri.EscapeDataString($"repository:{_name}:pull");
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

    private static void RequireSingleManifest(JsonElement manifest) =>
        ProducerRefusal.Unless(
            manifest.Count("schemaVersion") == 2
                && (manifest.Text("mediaType") is OciManifest or DockerManifest)
                && !manifest.TryGetProperty("manifests", out _),
            "Expected one image manifest, not an index"
        );
}

using System.Security.Cryptography;
using System.Text;

namespace AndreGoepel.Workflows.Producer;

/// <summary>The schema-1 record that binds one release to the retained build manifest and its image digest.</summary>
internal sealed record ReleaseAssociation(
    BuildConfiguration Configuration,
    PublishedRelease Release,
    RunTicket Build,
    RetainedManifest Manifest,
    string Digest
)
{
    internal const string DocumentName = "release-association.json";
    internal const string SummaryName = "release-association.md";

    internal string Image => $"{Configuration.Image}@{Digest}";

    internal byte[] Document() =>
        CanonicalJson.Write(json =>
        {
            json.WriteString("app_id", Configuration.AppId);
            json.WriteStartObject("image");
            json.WriteString("reference", Image);
            json.WriteString("tag", Release.Version.RegistryTag);
            json.WriteEndObject();
            json.WriteString("kind", "release-association");
            json.WriteStartObject("manifest");
            json.WriteStartObject("artifact");
            json.WriteString("digest", Manifest.ArchiveDigest);
            json.WriteNumber("id", Manifest.ArtifactId);
            json.WriteEndObject();
            json.WritePropertyName("document");
            StrictJson.Parse(Manifest.Document).WriteTo(json);
            json.WriteString(
                "sha256",
                Convert.ToHexStringLower(SHA256.HashData(Manifest.Document))
            );
            json.WriteEndObject();
            json.WriteStartObject("release");
            json.WriteNumber("id", Release.Id);
            json.WriteBoolean("prerelease", Release.Version.IsPrerelease);
            json.WriteString("published_at", Release.PublishedAt);
            json.WriteString("tag", Release.Version.Tag);
            json.WriteEndObject();
            json.WriteNumber("schema", 1);
        });

    internal byte[] Summary() =>
        Encoding.UTF8.GetBytes(
            string.Join(
                '\n',
                $"# Release {Release.Version.Tag}",
                "",
                $"- Source: `{Configuration.Repository.Name}@{Configuration.Commit}`",
                $"- Image: `{Image}`",
                $"- Readable tag: `{Configuration.Image}:{Release.Version.RegistryTag}`",
                $"- Build: {Build.RunId}, attempt {Build.Attempt}",
                $"- Manifest artifact: {Manifest.ArtifactId} (`{Manifest.ArchiveDigest}`)",
                "",
                "This association is not a production approval. Deploy by verified digest.",
                ""
            )
        );
}

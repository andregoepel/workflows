using System.Globalization;
using System.Text.Json;

namespace AndreGoepel.Workflows.Producer;

/// <summary>Binds an image to its source, recipe and original build through a fixed set of labels.</summary>
internal static class ImageRecipe
{
    internal const string Prefix = "io.github.deployment-producer.";

    internal static IReadOnlyDictionary<string, string> Labels(
        BuildConfiguration configuration,
        RunTicket build
    ) =>
        new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["org.opencontainers.image.source"] =
                "https://github.com/" + configuration.Repository.Name,
            ["org.opencontainers.image.revision"] = configuration.Commit,
            [Prefix + "contract"] = "2",
            [Prefix + "app"] = configuration.AppId,
            [Prefix + "repository-id"] = Format(configuration.Repository.Id),
            [Prefix + "workflow-id"] = Format(configuration.Build.Id),
            [Prefix + "workflow-path"] = configuration.Build.Path,
            [Prefix + "dockerfile"] = configuration.Dockerfile,
            [Prefix + "context"] = configuration.Context,
            [Prefix + "run_id"] = Format(build.RunId),
            [Prefix + "attempt"] = Format(build.Attempt),
            [Prefix + "number"] = Format(build.Number),
        };

    internal static RunTicket ReadOrigin(JsonElement image, BuildConfiguration configuration)
    {
        ProducerRefusal.Unless(
            image.Text("Os") == "linux" && image.Text("Architecture") == "amd64",
            "Image platform mismatch"
        );
        var labels = image.Member("Config").Member("Labels");
        var origin = new RunTicket(
            IdentityPatterns.ParseNumber(labels.Text(Prefix + "run_id")),
            IdentityPatterns.ParseNumber(labels.Text(Prefix + "attempt")),
            IdentityPatterns.ParseNumber(labels.Text(Prefix + "number"))
        );
        ProducerRefusal.Unless(
            Labels(configuration, origin)
                .All(expected => labels.Text(expected.Key) == expected.Value),
            "Image provenance or build recipe mismatch"
        );
        return origin;
    }

    private static string Format(long value) => value.ToString(CultureInfo.InvariantCulture);
}

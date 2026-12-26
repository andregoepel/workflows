using YamlDotNet.RepresentationModel;

namespace AndreGoepel.Workflows.Producer.Tests;

/// <summary>Reads the workflow files of this repository that the build copies next to the tests.</summary>
internal static class WorkflowFile
{
    private static readonly string Root = Path.Combine(AppContext.BaseDirectory, "Workflows");

    internal static IReadOnlyList<string> Names { get; } =
    [.. Directory.GetFiles(Root, "*.yml").Select(path => Path.GetFileName(path)!).Order()];

    internal static string Text(string name) => File.ReadAllText(Path.Combine(Root, name));

    internal static YamlNode Load(string name)
    {
        var yaml = new YamlStream();
        yaml.Load(new StringReader(Text(name)));
        return yaml.Documents[0].RootNode;
    }

    extension(YamlNode node)
    {
        internal string? Value(string key) => (node.Find(key) as YamlScalarNode)?.Value;

        internal YamlNode? Find(string key) =>
            node is YamlMappingNode map && map.Children.TryGetValue(key, out var child)
                ? child
                : null;

        internal IReadOnlyDictionary<string, string?> Pairs(string key) =>
            node.Find(key) is YamlMappingNode map
                ? map.Children.ToDictionary(
                    pair => ((YamlScalarNode)pair.Key).Value!,
                    pair => (pair.Value as YamlScalarNode)?.Value
                )
                : new Dictionary<string, string?>();

        internal YamlNode OnlyJob() =>
            Assert.Single(Assert.IsType<YamlMappingNode>(node.Find("jobs")).Children).Value;

        internal IReadOnlyList<YamlNode> Steps() =>
            Assert.IsType<YamlSequenceNode>(node.OnlyJob().Find("steps")).Children.ToArray();
    }
}

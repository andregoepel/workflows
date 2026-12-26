using System.Text;
using System.Text.Json;

namespace AndreGoepel.Workflows.Producer;

/// <summary>Reads the workflow inputs and admits them only when they name the calling repository itself.</summary>
internal static class CallerConfiguration
{
    internal static BuildConfiguration Read(Func<string, string?> environment)
    {
        var configuration = new BuildConfiguration(
            Required(environment, "INPUT_APP_ID"),
            new(
                Required(environment, "INPUT_SOURCE_REPOSITORY"),
                IdentityPatterns.ParseNumber(environment("INPUT_SOURCE_REPOSITORY_ID"))
            ),
            Required(environment, "GITHUB_SHA"),
            new(
                Required(environment, "INPUT_BUILD_WORKFLOW_PATH"),
                IdentityPatterns.ParseNumber(environment("INPUT_BUILD_WORKFLOW_ID"))
            ),
            ReadGates(Required(environment, "INPUT_GATES")),
            Required(environment, "INPUT_IMAGE"),
            Required(environment, "INPUT_DOCKERFILE"),
            Required(environment, "INPUT_CONTEXT")
        ).Validated();
        ProducerRefusal.Unless(
            configuration.Repository.Name == environment("GITHUB_REPOSITORY")
                && configuration.Repository.Id
                    == IdentityPatterns.ParseNumber(environment("GITHUB_REPOSITORY_ID")),
            "Inputs differ from caller repository"
        );
        return configuration;
    }

    internal static string Required(Func<string, string?> environment, string name)
    {
        var value = environment(name);
        ProducerRefusal.Unless(!string.IsNullOrEmpty(value), "Incomplete workflow environment");
        return value;
    }

    private static IReadOnlyList<MandatoryGate> ReadGates(string json) =>
        [
            .. StrictJson
                .Parse(Encoding.UTF8.GetBytes(json))
                .Properties()
                .Select(gate => new MandatoryGate(gate.Name, ReadWorkflow(gate.Value))),
        ];

    private static WorkflowIdentity ReadWorkflow(JsonElement value)
    {
        value.RequireFields("path", "id");
        return new(value.Text("path"), value.Number("id"));
    }
}

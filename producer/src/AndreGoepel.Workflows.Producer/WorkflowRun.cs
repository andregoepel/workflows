using System.Text.Json;

namespace AndreGoepel.Workflows.Producer;

/// <summary>One workflow run proven to be a main push of the configured commit in the source repository.</summary>
internal sealed record WorkflowRun(RunTicket Ticket, string Status, string? Conclusion)
{
    internal bool IsCompleted => Status == "completed";

    internal static WorkflowRun Read(
        JsonElement value,
        BuildConfiguration configuration,
        WorkflowIdentity workflow
    )
    {
        var ticket = new RunTicket(
            value.Number("id"),
            value.Number("run_attempt"),
            value.Number("run_number")
        );
        ProducerRefusal.Unless(
            value.Number("workflow_id") == workflow.Id && value.Text("path") == workflow.Path,
            "Run workflow mismatch"
        );
        RequireRepository(value.Member("repository"), configuration.Repository);
        RequireRepository(value.Member("head_repository"), configuration.Repository);
        ProducerRefusal.Unless(
            value.Text("event") == "push"
                && value.OptionalText("head_branch") == "main"
                && value.Text("head_sha") == configuration.Commit,
            "Run is not a same-commit main push"
        );
        return new(ticket, value.Text("status"), value.OptionalText("conclusion"));
    }

    internal WorkflowRun RequireSuccess()
    {
        ProducerRefusal.Unless(IsCompleted && Conclusion == "success", "Run did not succeed");
        return this;
    }

    internal static void RequireRepository(JsonElement value, RepositoryIdentity expected) =>
        ProducerRefusal.Unless(
            value.Number("id") == expected.Id && value.Text("full_name") == expected.Name,
            "Fork or repository mismatch"
        );
}

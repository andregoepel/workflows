namespace AndreGoepel.Workflows.Producer;

internal sealed record BuildConfiguration(
    string AppId,
    RepositoryIdentity Repository,
    string Commit,
    WorkflowIdentity Build,
    IReadOnlyList<MandatoryGate> Gates,
    string Image,
    string Dockerfile,
    string Context
)
{
    internal const int MostGates = 8;

    internal string CommitTag => "verified-v2-" + Commit;

    internal BuildConfiguration Validated()
    {
        Match(IdentityPatterns.Label.IsMatch(AppId));
        Match(IdentityPatterns.Repository.IsMatch(Repository.Name));
        RequireId(Repository.Id);
        Match(IdentityPatterns.Commit.IsMatch(Commit));
        ProducerRefusal.Unless(
            Gates.Count is >= 1 and <= MostGates,
            "One to eight mandatory gates required"
        );
        foreach (var gate in Gates)
            Match(IdentityPatterns.Label.IsMatch(gate.Name));
        ValidateWorkflows([Build, .. Gates.Select(gate => gate.Workflow)]);
        Match(IdentityPatterns.Image.IsMatch(Image));
        ProducerRefusal.Unless(
            Image.Split('/')[1] == Repository.Name.Split('/')[0].ToLowerInvariant(),
            "Image must belong to source owner"
        );
        ValidatePath(Dockerfile);
        if (Context != ".")
            ValidatePath(Context);
        return this;
    }

    private void ValidateWorkflows(IReadOnlyList<WorkflowIdentity> workflows)
    {
        foreach (var workflow in workflows)
        {
            Match(IdentityPatterns.WorkflowPath.IsMatch(workflow.Path));
            RequireId(workflow.Id);
        }
        ProducerRefusal.Unless(
            workflows.DistinctBy(workflow => workflow.Id).Count() == workflows.Count
                && workflows.DistinctBy(workflow => workflow.Path).Count() == workflows.Count
                && Gates.DistinctBy(gate => gate.Name).Count() == Gates.Count,
            "Workflow identities must be distinct"
        );
    }

    private static void ValidatePath(string path) =>
        ProducerRefusal.Unless(
            path.Length <= 512 && path.Split('/').All(IdentityPatterns.PathPart.IsMatch),
            "Build paths must be relative local paths"
        );

    private static void RequireId(long id) =>
        ProducerRefusal.Unless(id is > 0 and <= StrictJson.LargestNumber, "Invalid number");

    private static void Match(bool matched) => ProducerRefusal.Unless(matched, "Invalid identity");
}

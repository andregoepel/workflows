namespace AndreGoepel.Workflows.Producer;

/// <summary>The process boundary shared by all commands; tests replace every member.</summary>
internal sealed record CommandHost(
    Func<string, string?> Environment,
    HttpClient Client,
    ICommandRunner Commands,
    TimeProvider Time
)
{
    internal string Required(string name) => CallerConfiguration.Required(Environment, name);
}

namespace AndreGoepel.Workflows.Producer;

internal static class ProducerCommand
{
    internal static async Task<int> RunAsync(
        string[] arguments,
        CommandHost host,
        TextWriter output,
        TextWriter errors,
        CancellationToken cancellationToken
    )
    {
        switch (arguments)
        {
            case ["main-image"]:
                return await GuardAsync(
                    () => MainImageCommand.RunAsync(host, cancellationToken),
                    MainImageCommand.Refusal,
                    output,
                    errors
                );
            case ["release-image"]:
                return await GuardAsync(
                    () => ReleaseImageCommand.RunAsync(host, cancellationToken),
                    ReleaseImageCommand.Refusal,
                    output,
                    errors
                );
            case ["check-inputs"]:
                return await GuardAsync(
                    () => Task.FromResult(CheckInputs(host)),
                    "Workflow inputs refused",
                    output,
                    errors
                );
            case ["artifact-retention", .. var retention]:
                return await GuardAsync(
                    () =>
                        ArtifactRetentionCommand.RunAsync(
                            retention,
                            host,
                            output,
                            cancellationToken
                        ),
                    ArtifactRetentionCommand.Refusal,
                    output,
                    errors
                );
            default:
                await errors.WriteLineAsync(
                    "::error::Expected the main-image, release-image, check-inputs or artifact-retention command"
                );
                return 1;
        }
    }

    private static string CheckInputs(CommandHost host)
    {
        var configuration = CallerConfiguration.Read(host.Environment);
        return $"Workflow inputs accepted for {configuration.AppId}";
    }

    private static async Task<int> GuardAsync(
        Func<Task<string>> command,
        string withheldRefusal,
        TextWriter output,
        TextWriter errors
    )
    {
        try
        {
            await output.WriteLineAsync(await command());
            return 0;
        }
        catch (ProducerRefusal refusal)
        {
            await errors.WriteLineAsync("::error::" + refusal.Message);
            return 1;
        }
        // Other exceptions can carry signed addresses or response data, so their text is withheld.
        catch (Exception)
        {
            await errors.WriteLineAsync("::error::" + withheldRefusal);
            return 1;
        }
    }
}

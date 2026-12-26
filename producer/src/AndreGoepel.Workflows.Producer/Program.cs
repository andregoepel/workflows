using System.Runtime.InteropServices;
using AndreGoepel.Workflows.Producer;

using var cancellation = new CancellationTokenSource();
using var interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, Stop);
using var terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, Stop);
using var client = BoundedHttp.CreateClient();

return await ProducerCommand.RunAsync(
    args,
    new(
        Environment.GetEnvironmentVariable,
        client,
        new CommandRunner(Environment.GetEnvironmentVariable),
        TimeProvider.System
    ),
    Console.Out,
    Console.Error,
    cancellation.Token
);

void Stop(PosixSignalContext signal)
{
    signal.Cancel = true;
    cancellation.Cancel();
}

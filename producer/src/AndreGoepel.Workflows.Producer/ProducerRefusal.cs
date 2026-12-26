using System.Diagnostics.CodeAnalysis;

namespace AndreGoepel.Workflows.Producer;

/// <summary>Stops the producer with a fixed diagnostic that never contains response data or credentials.</summary>
internal sealed class ProducerRefusal(string message) : Exception(message)
{
    internal static void Unless([DoesNotReturnIf(false)] bool condition, string message)
    {
        if (!condition)
            throw new ProducerRefusal(message);
    }
}

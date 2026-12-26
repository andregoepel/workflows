using System.Globalization;
using System.Text.RegularExpressions;

namespace AndreGoepel.Workflows.Producer;

internal static partial class IdentityPatterns
{
    [GeneratedRegex(@"\A[0-9a-f]{40}\z")]
    internal static partial Regex Commit { get; }

    [GeneratedRegex(@"\Asha256:[0-9a-f]{64}\z")]
    internal static partial Regex Digest { get; }

    [GeneratedRegex(@"\A[a-z][a-z0-9-]{0,62}\z")]
    internal static partial Regex Label { get; }

    [GeneratedRegex(@"\A[A-Za-z0-9][A-Za-z0-9-]*/[A-Za-z0-9][A-Za-z0-9._-]*\z")]
    internal static partial Regex Repository { get; }

    [GeneratedRegex(@"\A\.github/workflows/[A-Za-z0-9_-]+\.ya?ml\z")]
    internal static partial Regex WorkflowPath { get; }

    [GeneratedRegex(@"\Aghcr\.io/[a-z0-9][a-z0-9._-]*(?:/[a-z0-9][a-z0-9._-]*)+\z")]
    internal static partial Regex Image { get; }

    [GeneratedRegex(@"\A[A-Za-z0-9_][A-Za-z0-9._-]*\z")]
    internal static partial Regex PathPart { get; }

    [GeneratedRegex(@"\A[1-9][0-9]{0,15}\z")]
    internal static partial Regex PositiveNumber { get; }

    [GeneratedRegex(@"\A[0-9]{1,9}\z")]
    internal static partial Regex RateLimit { get; }

    [GeneratedRegex(@"\A[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}Z\z")]
    internal static partial Regex Timestamp { get; }

    [GeneratedRegex(
        @"\Av(?:0|[1-9][0-9]*)(?:\.(?:0|[1-9][0-9]*)){2}"
            + @"(?<prerelease>-(?:0|[1-9][0-9]*|[0-9]*[A-Za-z-][0-9A-Za-z-]*)(?:\.(?:0|[1-9][0-9]*|[0-9]*[A-Za-z-][0-9A-Za-z-]*))*)?"
            + @"(?:\+[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?\z"
    )]
    internal static partial Regex ReleaseTag { get; }

    internal static long ParseNumber(string? value)
    {
        ProducerRefusal.Unless(
            value is not null && PositiveNumber.IsMatch(value),
            "Invalid number"
        );
        var number = long.Parse(value, CultureInfo.InvariantCulture);
        ProducerRefusal.Unless(number <= StrictJson.LargestNumber, "Invalid number");
        return number;
    }

    internal static DateTimeOffset ParseTimestamp(string value)
    {
        ProducerRefusal.Unless(
            Timestamp.IsMatch(value)
                && DateTimeOffset.TryParse(
                    value,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal,
                    out _
                ),
            "Invalid identity"
        );
        return DateTimeOffset.Parse(value, CultureInfo.InvariantCulture);
    }
}

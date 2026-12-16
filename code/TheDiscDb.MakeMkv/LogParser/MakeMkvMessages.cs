namespace MakeMkv;

/// <summary>
/// Reads the MSG rows of a MakeMKV robot-mode log.
/// </summary>
public static class MakeMkvMessages
{
    public const string VersionCode = "1005";
    public const string JavaRuntimeFoundCode = "3344";
    public const string JavaRuntimeMissingCode = "3345";
    public const string ExternalProgramFailedCode = "4041";

    public static IEnumerable<MessageLogLine> Parse(string logText)
    {
        ArgumentNullException.ThrowIfNull(logText);

        foreach (string line in logText.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.StartsWith("MSG:", StringComparison.Ordinal))
            {
                yield return MessageLogLine.Parse(line);
            }
        }
    }

    /// <summary>
    /// Returns the MakeMKV startup banner (MSG:1005) when the log reports exactly one distinct banner; otherwise null.
    /// </summary>
    public static string? GetVersionBanner(string logText)
    {
        string[] banners = Parse(logText)
            .Where(message => message.Code == VersionCode && !string.IsNullOrWhiteSpace(message.Message))
            .Select(message => message.Message!.Trim())
            .Distinct(StringComparer.Ordinal)
            .Take(2)
            .ToArray();
        return banners.Length == 1 ? banners[0] : null;
    }
}

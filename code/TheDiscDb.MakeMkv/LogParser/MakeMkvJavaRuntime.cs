namespace MakeMkv;

public enum MakeMkvJavaStatus
{
    /// <summary>The log has no MSG rows, so Java runtime use cannot be determined.</summary>
    Unknown,

    /// <summary>The log has MSG rows but no Java runtime message; MakeMKV did not attempt BD-J emulation.</summary>
    NotReported,

    /// <summary>MakeMKV located a Java runtime (MSG:3344) and did not report a launch failure.</summary>
    Ran,

    /// <summary>MakeMKV could not execute Java (MSG:4041 for 'java'), so BD-J titles were not discovered.</summary>
    Failed,

    /// <summary>The disc requires Java but MakeMKV found no runtime (MSG:3345); BD-J titles were not discovered.</summary>
    Missing
}

/// <summary>
/// Classifies a MakeMKV log by its BD-J Java runtime state. On BD-J discs the title list MakeMKV reports depends on
/// whether Java ran, so logs with different states are not comparable.
/// </summary>
public sealed record MakeMkvJavaRuntime(MakeMkvJavaStatus Status, string? Runtime)
{
    public static MakeMkvJavaRuntime Analyze(string logText)
    {
        bool messages = false;
        string? runtime = null;
        bool found = false;
        bool failed = false;
        bool missing = false;
        foreach (var message in MakeMkvMessages.Parse(logText))
        {
            messages = true;
            switch (message.Code)
            {
                case MakeMkvMessages.JavaRuntimeFoundCode:
                    found = true;
                    runtime ??= message.Params.Count > 0 ? Unescape(message.Params[^1]) : null;
                    break;
                case MakeMkvMessages.JavaRuntimeMissingCode:
                    missing = true;
                    break;
                // MSG:4041 reports any external program that failed to start; only a failed 'java' launch counts.
                case MakeMkvMessages.ExternalProgramFailedCode when message.Params.Count > 0 && IsJava(message.Params[0]):
                    failed = true;
                    break;
            }
        }

        var status = missing ? MakeMkvJavaStatus.Missing
            : failed ? MakeMkvJavaStatus.Failed
            : found ? MakeMkvJavaStatus.Ran
            : messages ? MakeMkvJavaStatus.NotReported
            : MakeMkvJavaStatus.Unknown;
        return new MakeMkvJavaRuntime(status, runtime);
    }

    private static bool IsJava(string program)
        => Path.GetFileNameWithoutExtension(Unescape(program).Replace('\\', '/')).Equals("java", StringComparison.OrdinalIgnoreCase);

    private static string Unescape(string value) => value.Replace("\\\\", "\\", StringComparison.Ordinal);
}

using Microsoft.AspNetCore.Components;

namespace TheDiscDb.Components.Controls;

public partial class SubmissionAge
{
    [Parameter] public DateTimeOffset? Timestamp { get; set; }

    public static string FormatAge(DateTimeOffset timestamp, DateTimeOffset now)
    {
        var age = now - timestamp;
        if (age.TotalMinutes < 1) return "Just now";
        if (age.TotalHours < 1) return $"{(int)age.TotalMinutes}m";
        if (age.TotalDays < 1) return $"{(int)age.TotalHours}h";
        return $"{(int)age.TotalDays}d";
    }
}

namespace TheDiscDb.InputModels;

using System.Collections.Generic;

public static class PartialReasonChoices
{
    public const string NoteInstructions = "Provide as much detail as you can to help others understand what is missing.";

    public static IReadOnlyDictionary<string, string> Release { get; } = new Dictionary<string, string>
    {
        [nameof(ReleasePartialReason.OnlyOwnThisFormat)] = "Only this format has been contributed",
        [nameof(ReleasePartialReason.MissingDisc)] = "One or more discs are missing",
        [nameof(ReleasePartialReason.DiscDamagedOrUnreadable)] = "A disc is damaged or unreadable",
        [nameof(ReleasePartialReason.Other)] = "Other"
    }.AsReadOnly();

    public static IReadOnlyDictionary<string, string> Disc { get; } = new Dictionary<string, string>
    {
        [nameof(DiscPartialReason.OnlyIdentifyingMainFeature)] = "Only the main feature is identified",
        [nameof(DiscPartialReason.ExtrasOutOfScope)] = "Extras still need identification",
        [nameof(DiscPartialReason.Other)] = "Other"
    }.AsReadOnly();

    public static string? EditableDiscReason(string? reason) =>
        reason == nameof(DiscPartialReason.LogsOnlyForOthersToComplete) ? null : reason;

    public static DiscPartialReason? EditableDiscReason(DiscPartialReason? reason) =>
        reason == DiscPartialReason.LogsOnlyForOthersToComplete ? null : reason;

    public static string Label(ReleasePartialReason reason) =>
        Release.TryGetValue(reason.ToString(), out var label) ? label : "Missing discs";

    public static string Label(DiscPartialReason reason) =>
        reason == DiscPartialReason.LogsOnlyForOthersToComplete ? "Logs provided for others to complete" :
            Disc.TryGetValue(reason.ToString(), out var label) ? label : "Partial identification";
}

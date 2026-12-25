namespace TheDiscDb.InputModels;

using System;
using System.Text.Json.Serialization;

public static class PartialDeclarations
{
    public static ReleasePartialDeclaration? Normalize(ReleasePartialDeclaration? value)
    {
        if (value is null) return null;
        if (!Enum.IsDefined(value.Reason)) throw new ArgumentException("Choose a valid missing-disc reason.");
        return value with { Note = NormalizeNote(value.Note) };
    }

    public static DiscPartialDeclaration? Normalize(DiscPartialDeclaration? value)
    {
        if (value is null) return null;
        if (!Enum.IsDefined(value.Reason)) throw new ArgumentException("Choose a valid identification reason.");
        return value with { Note = NormalizeNote(value.Note) };
    }

    public static ReleasePartialDeclaration? ReleaseDraft(PartialStateAction action, string? reason, string? note)
    {
        ValidateAction(action, reason, note);
        if (action != PartialStateAction.Set) return null;
        if (!Enum.TryParse<ReleasePartialReason>(reason, out var parsed) || !Enum.IsDefined(parsed) || parsed.ToString() != reason)
            throw new ArgumentException("Choose a valid missing-disc reason.");
        return Normalize(new ReleasePartialDeclaration(parsed, note));
    }

    public static DiscPartialDeclaration? DiscDraft(PartialStateAction action, string? reason, string? note)
    {
        ValidateAction(action, reason, note);
        if (action != PartialStateAction.Set) return null;
        if (!Enum.TryParse<DiscPartialReason>(reason, out var parsed) || !Enum.IsDefined(parsed) || parsed.ToString() != reason)
            throw new ArgumentException("Choose a valid identification reason.");
        return Normalize(new DiscPartialDeclaration(parsed, note));
    }

    private static void ValidateAction(PartialStateAction action, string? reason, string? note)
    {
        if (!Enum.IsDefined(action)) throw new ArgumentException("Choose a valid partial-state action.");
        if (action != PartialStateAction.Set && (reason != null || note != null))
            throw new ArgumentException("Keep and Clear cannot include a partial reason or note.");
    }

    private static string NormalizeNote(string? note)
    {
        if (string.IsNullOrWhiteSpace(note)) throw new ArgumentException("Provide a note explaining what is missing.");
        var normalized = note.Trim();
        if (normalized.Length > 1000) throw new ArgumentException("The public note cannot exceed 1,000 characters.");
        return normalized;
    }
}

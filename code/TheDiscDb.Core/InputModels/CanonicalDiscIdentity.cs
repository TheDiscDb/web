namespace TheDiscDb.InputModels;

using System;

public static class CanonicalDiscIdentity
{
    public static string? Key(string? format, string? contentHash) =>
        string.IsNullOrWhiteSpace(format) || string.IsNullOrWhiteSpace(contentHash)
            ? null : $"{format.Trim().ToUpperInvariant()}|{contentHash.Trim().ToUpperInvariant()}";

    public static bool Matches(string? leftFormat, string? leftHash, string? rightFormat, string? rightHash) =>
        Key(leftFormat, leftHash) is { } left && left == Key(rightFormat, rightHash);

    public static bool PartEquals(string? left, string? right) =>
        string.Equals(left?.Trim(), right?.Trim(), StringComparison.OrdinalIgnoreCase);
}

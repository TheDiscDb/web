namespace TheDiscDb.InputModels;

using System;
using System.Text.Json.Serialization;

public sealed record ReleasePartialDeclaration(
    [property: JsonPropertyName("reason"), JsonRequired] ReleasePartialReason Reason,
    [property: JsonPropertyName("note"), JsonRequired] string? Note);

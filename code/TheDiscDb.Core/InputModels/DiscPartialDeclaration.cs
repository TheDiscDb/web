namespace TheDiscDb.InputModels;

using System;
using System.Text.Json.Serialization;

public sealed record DiscPartialDeclaration(
    [property: JsonPropertyName("reason"), JsonRequired] DiscPartialReason Reason,
    [property: JsonPropertyName("note"), JsonRequired] string? Note);

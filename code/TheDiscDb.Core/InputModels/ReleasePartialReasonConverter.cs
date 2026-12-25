namespace TheDiscDb.InputModels;

using System;
using System.Text.Json.Serialization;

public sealed class ReleasePartialReasonConverter() : JsonStringEnumConverter<ReleasePartialReason>(null, false);

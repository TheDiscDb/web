namespace TheDiscDb.InputModels;

using System;
using System.Text.Json.Serialization;
public sealed class DiscPartialReasonConverter() : JsonStringEnumConverter<DiscPartialReason>(null, false);

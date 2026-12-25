namespace TheDiscDb.InputModels;

using System;
using System.Text.Json.Serialization;

[JsonConverter(typeof(DiscPartialReasonConverter))]
public enum DiscPartialReason
{
    OnlyIdentifyingMainFeature = 1,
    ExtrasOutOfScope,
    LogsOnlyForOthersToComplete,
    Other
}

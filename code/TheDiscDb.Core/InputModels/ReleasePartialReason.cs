namespace TheDiscDb.InputModels;

using System;
using System.Text.Json.Serialization;

[JsonConverter(typeof(ReleasePartialReasonConverter))]
public enum ReleasePartialReason
{
    OnlyOwnThisFormat = 1,
    MissingDisc,
    DiscDamagedOrUnreadable,
    Other
}

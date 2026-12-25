namespace TheDiscDb.InputModels;

using System;
using System.Text.Json.Serialization;

[JsonConverter(typeof(PartialStateActionConverter))]
public enum PartialStateAction { Keep, Set, Clear }

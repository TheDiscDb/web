namespace TheDiscDb.InputModels;

using System;
using System.Text.Json.Serialization;
public sealed class PartialStateActionConverter() : JsonStringEnumConverter<PartialStateAction>(null, false);

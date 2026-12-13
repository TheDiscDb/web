namespace TheDiscDb.Data.Import;

using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>
/// Serializer settings for the data repository's JSON files.
/// </summary>
public static class ImportJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };
}
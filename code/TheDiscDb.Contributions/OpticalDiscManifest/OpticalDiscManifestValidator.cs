using System.Text;
using System.Text.Json;
using TheDiscDb.OpticalDiscManifest.Validation;

namespace TheDiscDb.Contributions.OpticalDiscManifest;

public sealed record OpticalDiscManifestParseResult(OpticalDiscManifestDocument? Document, string? Error)
{
    public bool IsValid => Document is not null;
    public static OpticalDiscManifestParseResult Failure(string error) => new(null, error);
    public static OpticalDiscManifestParseResult Success(OpticalDiscManifestDocument document) => new(document, null);
}

public sealed class OpticalDiscManifestValidator
{
    private static readonly Lazy<OpticalDiscManifestSchemaValidator> Validator = new();

    public OpticalDiscManifestParseResult Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return OpticalDiscManifestParseResult.Failure("The manifest file is empty.");
        }

        if (Encoding.UTF8.GetByteCount(json) > OpticalDiscManifestConformance.MaxDocumentBytes)
        {
            return OpticalDiscManifestParseResult.Failure("The manifest exceeds the 32 MiB document limit.");
        }

        var validation = Validator.Value.Validate(Encoding.UTF8.GetBytes(json));
        if (!validation.IsValid)
        {
            return OpticalDiscManifestParseResult.Failure(
                "The manifest is not valid JSON or does not conform to the Optical Disc Manifest v1 schema and semantic rules. "
                + string.Join(" ", validation.Errors.Take(5))
                + " Older draft manifests with extensions, display-string sample rates or two-letter languages must be regenerated.");
        }

        try
        {
            var document = JsonSerializer.Deserialize<OpticalDiscManifestDocument>(
                json, OpticalDiscManifestDocument.SerializerOptions);
            return document?.Disc is not null
                ? OpticalDiscManifestParseResult.Success(document)
                : OpticalDiscManifestParseResult.Failure("The manifest does not describe a disc.");
        }
        catch (JsonException ex)
        {
            return OpticalDiscManifestParseResult.Failure($"The manifest could not be read: {ex.Message}");
        }
    }

    /// <summary>
    /// Reads historical internal artifacts without asserting final-spec conformance.
    /// Never use this reader as a fallback for new uploads.
    /// </summary>
    public static OpticalDiscManifestParseResult ParseStoredDraft(string json)
    {
        if (Encoding.UTF8.GetByteCount(json) > OpticalDiscManifestConformance.MaxDocumentBytes)
        {
            return OpticalDiscManifestParseResult.Failure("The stored draft exceeds the 32 MiB document limit.");
        }

        try
        {
            using var parsed = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                MaxDepth = OpticalDiscManifestConformance.MaxDepth
            });
            var jsonErrors = OpticalDiscManifestConformance.CheckJson(parsed.RootElement);
            if (jsonErrors.Count > 0)
            {
                return OpticalDiscManifestParseResult.Failure(string.Join(" ", jsonErrors.Take(5)));
            }

            var document = JsonSerializer.Deserialize<OpticalDiscManifestDocument>(
                json, OpticalDiscManifestDocument.SerializerOptions);
            if (document?.SchemaVersion != OpticalDiscManifestDocument.SupportedSchemaVersion || document.Disc is null)
            {
                return OpticalDiscManifestParseResult.Failure("The stored draft must describe a schemaVersion 1 disc.");
            }

            if (parsed.RootElement.TryGetProperty("extensions", out var extensions))
            {
                document.Extensions = extensions.Deserialize<Dictionary<string, JsonElement>>(
                    OpticalDiscManifestDocument.SerializerOptions);
            }

            return OpticalDiscManifestParseResult.Success(document);
        }
        catch (JsonException ex)
        {
            return OpticalDiscManifestParseResult.Failure($"The stored draft is not valid JSON: {ex.Message}");
        }
    }
}

using System.Text.Json;
using Json.Schema;
using TheDiscDb.OpticalDiscManifest.Models;

namespace TheDiscDb.OpticalDiscManifest.Validation;

public sealed class OpticalDiscManifestSchemaValidator
{
    private const string ResourceName =
        "TheDiscDb.OpticalDiscManifest.Schema.optical-disc-manifest-v1.schema.json";

    private readonly JsonSchema schema;

    public OpticalDiscManifestSchemaValidator()
    {
        using var stream = typeof(OpticalDiscManifestSchemaValidator)
            .Assembly
            .GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Embedded schema '{ResourceName}' was not found.");
        using var schemaDocument = JsonDocument.Parse(stream);
        schema = JsonSchema.Build(
            schemaDocument.RootElement.Clone(),
            new BuildOptions
            {
                Dialect = Dialect.Draft202012,
                SchemaRegistry = new SchemaRegistry(),
            });
    }

    public ManifestValidationResult Validate(byte[] json)
    {
        if (json.Length > OpticalDiscManifestConformance.MaxDocumentBytes)
        {
            return new(false, ["Manifest exceeds the 32 MiB document limit."]);
        }

        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                MaxDepth = OpticalDiscManifestConformance.MaxDepth
            });
            return Validate(document.RootElement);
        }
        catch (JsonException ex)
        {
            return new(false, [$"Invalid manifest JSON: {ex.Message}"]);
        }
    }

    private ManifestValidationResult Validate(JsonElement root)
    {
        var jsonErrors = OpticalDiscManifestConformance.CheckJson(root);
        if (jsonErrors.Count > 0)
        {
            return new(false, jsonErrors);
        }

        var results = schema.Evaluate(
            root,
            new EvaluationOptions
            {
                OutputFormat = OutputFormat.List,
            });

        if (results.IsValid)
        {
            var semanticErrors = OpticalDiscManifestConformance.CheckSemantics(root);
            return new(semanticErrors.Count == 0, semanticErrors);
        }

        var errors = (results.Details ?? [])
            .Where(detail => !detail.IsValid)
            .SelectMany(detail => detail.Errors?.Select(error =>
                $"{detail.InstanceLocation}: {error.Value}") ?? [])
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        return new ManifestValidationResult(
            false,
            errors.Length > 0 ? errors : ["Manifest does not satisfy the bundled JSON Schema."]);
    }
}

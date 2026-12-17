using System.Text;
using TheDiscDb.OpticalDiscManifest.Generation;
using TheDiscDb.OpticalDiscManifest.Validation;
using TheDiscDb.OpticalDiscManifest.Models;
using TheDiscDb.OpticalDiscParsers.Bdmv;
using TheDiscDb.OpticalDiscParsers.Input;

namespace TheDiscDb.OpticalDiscParsers.Tests;

public sealed class OdmConformanceTests
{
    [Fact]
    public void CanonicalDocuments_HaveTheSameConformanceInTheImplementation()
    {
        string root = Path.Combine(AppContext.BaseDirectory, "odm-conformance");
        var files = Directory.GetFiles(root, "*.json", SearchOption.AllDirectories);
        Assert.NotEmpty(files);
        var validator = new OpticalDiscManifestSchemaValidator();
        foreach (string file in files)
        {
            bool expected = !file.Contains($"{Path.DirectorySeparatorChar}invalid{Path.DirectorySeparatorChar}");
            var actual = validator.Validate(File.ReadAllBytes(file));
            Assert.True(actual.IsValid == expected, $"{file}: {string.Join("; ", actual.Errors)}");
        }
    }

    [Theory]
    [InlineData("en", "eng")]
    [InlineData("iw", "heb")]
    [InlineData("in", "ind")]
    [InlineData("ger", "ger")]
    [InlineData("deu", "deu")]
    [InlineData(" ENG ", "eng")]
    [InlineData("und", null)]
    [InlineData("zz", null)]
    public void LanguageMapping_IsDeterministicAndPreservesThreeLetterDeclarations(string input, string? expected)
        => Assert.Equal(expected, ManifestStreamMapper.NormalizeLanguage(input));

    [Fact]
    public void DuplicateJsonKeys_AreRejectedBeforeSchemaValidation()
    {
        var result = new OpticalDiscManifestSchemaValidator().Validate(Encoding.UTF8.GetBytes(
            """{"schemaVersion":1,"schemaVersion":1}"""));
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.Contains("Duplicate JSON key"));
    }

    [Fact]
    public void NormalizedInventory_PreservesCaseButRejectsNfcCollisions()
    {
        var diagnostics = new List<ManifestDiagnostic>();
        var catalog = DiscFileCatalog.NormalizeFiles(
            [new InventoryFile("README"), new InventoryFile("readme"),
             new InventoryFile("caf\u00e9.txt"), new InventoryFile("cafe\u0301.txt")], diagnostics);

        Assert.Equal(3, catalog.Count);
        Assert.Contains(catalog, file => file.Path == "README");
        Assert.Contains(catalog, file => file.Path == "readme");
        Assert.Contains(diagnostics, item => item.Code == "ODM_PATH_DUPLICATE" && item.Severity == "error");
    }

    [Fact]
    public async Task ClpiStreams_PreserveDeclaredOrderInsteadOfSortingPids()
    {
        byte[] bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "fixtures", "CLPI", "BD-A", "00000.clpi"));
        var parsed = await new ClpiParser(new MemoryOpticalDiscReader(bytes)).ParseAsync();
        var clpi = Assert.IsType<TheDiscDb.OpticalDiscParsers.Bdmv.Models.ClpiFile>(parsed.Value);
        var declared = clpi.Programs[0].Streams.OrderByDescending(stream => stream.Pid).ToArray();
        Assert.True(declared.Length > 1);
        var reordered = clpi with
        {
            Programs = [clpi.Programs[0] with { Streams = declared }],
            ExtensionStreams = []
        };

        var streams = ManifestStreamMapper.CreateClpiStreams(reordered);

        Assert.Equal(declared.Select(stream => (int?)stream.Pid), streams.Select(stream => stream.Pid));
    }

    [Fact]
    public void OversizedArrays_AreRejectedBeforeSchemaEvaluation()
    {
        string json = "[" + string.Join(',', Enumerable.Repeat("0", OpticalDiscManifestConformance.MaxArrayItems + 1)) + "]";
        var result = new OpticalDiscManifestSchemaValidator().Validate(Encoding.UTF8.GetBytes(json));
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.Contains("item limit"));
    }

    private sealed record InventoryFile(string Path) : IManifestDiscFile
    {
        public long Size => 1;
        public ValueTask<byte[]> ReadBytesAsync(long maxAllowedSize, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Inventory normalization must not read payload bytes.");
    }
}

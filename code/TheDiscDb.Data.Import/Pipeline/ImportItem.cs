using IMDbApiLib.Models;
using TheDiscDb.ImportModels;
using TheDiscDb.InputModels;

namespace TheDiscDb.Data.Import.Pipeline;

public class ImportItem
{
    public MediaItem MediaItem { get; set; }
    public Boxset Boxset { get; set; }
    public MetadataFile Metadata { get; set; }
    public TitleData ImdbData { get; set; }
    public TmdbMetadata TmdbData { get; set; }
    public string BasePath { get; set; }
    public ReleaseImportScope? ReleaseScope { get; set; }
    public ExistingReleaseAddition? ExistingReleaseAddition { get; set; }
    public ImportDiagnostics? Diagnostics { get; set; }
}
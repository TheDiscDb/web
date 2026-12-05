using GreenDonut;
using Microsoft.EntityFrameworkCore;
using TheDiscDb.InputModels;
using TheDiscDb.Web.Data;

namespace TheDiscDb.Data.GraphQL;

internal sealed record DiscMetadata(int Id, string? Format, string? ContentHash);

internal sealed class ReleaseDiscMetadataDataLoader(
    IDbContextFactory<SqlServerDataContext> dbFactory,
    IBatchScheduler batchScheduler,
    DataLoaderOptions options) : BatchDataLoader<int, DiscMetadata?>(batchScheduler, options)
{
    protected override async Task<IReadOnlyDictionary<int, DiscMetadata?>> LoadBatchAsync(
        IReadOnlyList<int> ids, CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var rows = await db.Discs
            .Where(d => ids.Contains(d.Id))
            .Select(d => new DiscMetadata(d.Id, d.Format, d.ContentHash))
            .ToListAsync(cancellationToken);
        var metadata = rows.ToDictionary(d => d.Id);
        return ids.ToDictionary(id => id, id => metadata.GetValueOrDefault(id));
    }
}

internal sealed class ReleaseDiscDetailsDataLoader(
    IDbContextFactory<SqlServerDataContext> dbFactory,
    IBatchScheduler batchScheduler,
    DataLoaderOptions options) : BatchDataLoader<int, Disc?>(batchScheduler, options)
{
    protected override async Task<IReadOnlyDictionary<int, Disc?>> LoadBatchAsync(
        IReadOnlyList<int> ids, CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var rows = await db.Discs
            .AsNoTrackingWithIdentityResolution()
            .AsSplitQuery()
            .Where(d => ids.Contains(d.Id))
            .Include(d => d.Titles)
            .ThenInclude(t => t.Item!)
            .ThenInclude(i => i.Chapters)
            .Include(d => d.Titles)
            .ThenInclude(t => t.Tracks)
            .ToListAsync(cancellationToken);
        var discs = rows.ToDictionary(d => d.Id);
        return ids.ToDictionary(id => id, id => discs.GetValueOrDefault(id));
    }
}

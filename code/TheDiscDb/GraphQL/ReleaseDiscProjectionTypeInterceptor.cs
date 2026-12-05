using HotChocolate.Configuration;
using HotChocolate.Data.Filters.Expressions;
using HotChocolate.Data.Sorting.Expressions;
using HotChocolate.Resolvers;
using HotChocolate.Types.Descriptors.Definitions;
using Microsoft.EntityFrameworkCore;
using TheDiscDb.InputModels;
using TheDiscDb.Web.Data;

namespace TheDiscDb.Data.GraphQL;

public class ReleaseDiscProjectionTypeInterceptor : TypeInterceptor
{
    private const string LoadedDiscGraphKey = "ReleaseDiscLoadedGraph";

    public override void OnAfterInitialize(
        ITypeDiscoveryContext discoveryContext,
        DefinitionBase definition)
    {
        if (definition is not ObjectTypeDefinition typeDef
            || typeDef.RuntimeType != typeof(ReleaseDisc))
        {
            return;
        }

        var discIdField = typeDef.Fields.FirstOrDefault(
            f => f.Member?.Name == "DiscId");

        if (discIdField != null)
        {
            discIdField.ContextData["IsProjectedKey"] = true;
        }
    }

    public override void OnBeforeCompleteType(
        ITypeCompletionContext completionContext,
        DefinitionBase definition)
    {
        if (definition is not ObjectTypeDefinition typeDef)
        {
            return;
        }

        if (typeDef.RuntimeType == typeof(Title))
        {
            AddLoadedCollectionMiddleware(typeDef, "tracks");
            return;
        }

        if (typeDef.RuntimeType == typeof(DiscItemReference))
        {
            AddLoadedCollectionMiddleware(typeDef, "chapters");
            return;
        }

        if (typeDef.RuntimeType == typeof(Disc))
        {
            AddLoadedCollectionMiddleware(typeDef, "titles");
            return;
        }

        if (typeDef.RuntimeType != typeof(ReleaseDisc))
        {
            return;
        }

        SetMetadataResolver(typeDef, "format", static d => d.Format);
        SetMetadataResolver(typeDef, "contentHash", static d => d.ContentHash);
        SetTitlesResolver(typeDef);
        SetGlobalDiscIdResolver(typeDef);
        SetFingerprintResolver(typeDef);
    }

    // The output globalDiscId is the pressing's *effective* id: its own stored value, or — when it
    // stores none — the single id shared by the other release-discs of the same canonical disc (the
    // same content sold in another product, e.g. a boxset copy referenced via .ref). This is
    // display-only; the where-filter still binds to the stored column (see ReleaseDiscFilterType).
    private static void SetGlobalDiscIdResolver(ObjectTypeDefinition typeDef)
    {
        var field = typeDef.Fields.FirstOrDefault(f => f.Name == "globalDiscId");
        if (field is null)
        {
            return;
        }

        field.PureResolver = null;
        field.Resolver = async context =>
        {
            var releaseDisc = context.Parent<ReleaseDisc>();
            if (releaseDisc.DiscId <= 0)
            {
                return releaseDisc.GlobalDiscId;
            }

            // The stored column isn't projected once this field has a resolver, so read this
            // release-disc's own id and its siblings' ids fresh (indexed on DiscId).
            var dbFactory = context.Service<IDbContextFactory<SqlServerDataContext>>();
            await using var db = dbFactory.CreateDbContext();
            var rows = await db.ReleaseDiscs
                .AsNoTracking()
                .Where(rd => rd.DiscId == releaseDisc.DiscId)
                .Select(rd => new { rd.Id, rd.GlobalDiscId })
                .ToListAsync(context.RequestAborted);

            var own = rows.FirstOrDefault(r => r.Id == releaseDisc.Id)?.GlobalDiscId;
            return !string.IsNullOrEmpty(own)
                ? own
                : ReleaseDiscExtensions.EffectiveGlobalDiscId(rows.Select(r => r.GlobalDiscId));
        };
    }

    private static void SetFingerprintResolver(ObjectTypeDefinition typeDef)
    {
        var field = typeDef.Fields.FirstOrDefault(f => f.Name == "fingerprint");
        if (field is null)
        {
            return;
        }

        field.PureResolver = null;
        field.Resolver = async context =>
        {
            var releaseDisc = context.Parent<ReleaseDisc>();
            if (releaseDisc.DiscId <= 0)
            {
                return releaseDisc.Fingerprint;
            }

            var dbFactory = context.Service<IDbContextFactory<SqlServerDataContext>>();
            await using var db = dbFactory.CreateDbContext();
            var rows = await db.ReleaseDiscs
                .AsNoTracking()
                .Where(rd => rd.DiscId == releaseDisc.DiscId)
                .Select(rd => new { rd.Id, rd.Fingerprint })
                .ToListAsync(context.RequestAborted);

            var own = rows.FirstOrDefault(r => r.Id == releaseDisc.Id)?.Fingerprint;
            return !string.IsNullOrEmpty(own)
                ? own
                : ReleaseDiscExtensions.EffectiveFingerprint(rows.Select(r => r.Fingerprint));
        };
    }

    private static void SetMetadataResolver(
        ObjectTypeDefinition typeDef,
        string fieldName,
        Func<DiscMetadata, string?> getValue)
    {
        var field = typeDef.Fields.FirstOrDefault(f => f.Name == fieldName);
        if (field is null)
        {
            return;
        }

        field.PureResolver = null;
        field.Resolver = async context =>
        {
            var releaseDisc = context.Parent<ReleaseDisc>();
            if (releaseDisc.Disc is { } disc)
            {
                return getValue(new DiscMetadata(disc.Id, disc.Format, disc.ContentHash));
            }

            if (releaseDisc.DiscId <= 0)
            {
                return null;
            }

            var loader = context.DataLoader<ReleaseDiscMetadataDataLoader>();
            var loaded = await loader.LoadAsync(releaseDisc.DiscId, context.RequestAborted);
            return loaded is null ? null : getValue(loaded);
        };
    }

    private static void SetTitlesResolver(ObjectTypeDefinition typeDef)
    {
        var field = typeDef.Fields.FirstOrDefault(f => f.Name == "titles");
        if (field is null)
        {
            return;
        }

        AddLoadedCollectionMiddleware(typeDef, "titles", startsLoadedGraph: true);
        field.PureResolver = null;
        field.Resolver = async context =>
        {
            var releaseDisc = context.Parent<ReleaseDisc>();
            if (releaseDisc.Disc is { } disc)
            {
                return disc.Titles;
            }

            if (releaseDisc.DiscId <= 0)
            {
                return Array.Empty<Title>();
            }

            var loader = context.DataLoader<ReleaseDiscDetailsDataLoader>();
            var loaded = await loader.LoadAsync(releaseDisc.DiscId, context.RequestAborted);
            return loaded?.Titles ?? Array.Empty<Title>();
        };
    }

    private static void AddLoadedCollectionMiddleware(
        ObjectTypeDefinition typeDef, string fieldName, bool startsLoadedGraph = false)
    {
        var field = typeDef.Fields.FirstOrDefault(f => f.Name == fieldName);
        if (field is null)
        {
            return;
        }

        // These collections bypass projection, including its inherited "already applied" flags.
        field.MiddlewareDefinitions.Insert(0, new FieldMiddlewareDefinition(
            next => async context =>
            {
                if (startsLoadedGraph)
                {
                    context.SetScopedState(LoadedDiscGraphKey, true);
                }

                if (context.GetScopedStateOrDefault<bool>(LoadedDiscGraphKey))
                {
                    context.SetLocalState(QueryableFilterProvider.SkipFilteringKey, false);
                    context.SetLocalState(QueryableSortProvider.SkipSortingKey, false);
                }

                await next(context);
            },
            key: "ReleaseDiscCollectionArguments"));
    }
}

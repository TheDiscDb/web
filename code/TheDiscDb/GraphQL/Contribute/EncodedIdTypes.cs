using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using System.Security.Claims;
using HotChocolate.Configuration;
using HotChocolate.Data.Filters;
using HotChocolate.Data.Filters.Expressions;
using HotChocolate.Language;
using Microsoft.EntityFrameworkCore;
using TheDiscDb.Naming;
using TheDiscDb.Services.Admin;
using TheDiscDb.Services.Server;
using TheDiscDb.Web.Data;

namespace TheDiscDb.GraphQL.Contribute;

public abstract class EncodedIdTypeExtension<T> : ObjectTypeExtension<T>
    where T : IHasId
{
    protected override void Configure(IObjectTypeDescriptor<T> descriptor)
    {
        // Ensure Id is always projected so it's available for encodedId resolution
        descriptor.Field(x => x.Id).IsProjected(true);

        descriptor.Field("encodedId")
            .Type<NonNullType<EncodedIdType>>()
            .Resolve(context =>
            {
                var encoder = context.Service<IdEncoder>();
                var parent = context.Parent<T>();
                var id = encoder.Encode(parent.Id);
                return id;
            });
    }
}

public class ContributionTypeExtension : EncodedIdTypeExtension<UserContribution>
{
    protected override void Configure(IObjectTypeDescriptor<UserContribution> descriptor)
    {
        base.Configure(descriptor);

        descriptor.Field(t => t.IsExistingRelease)
            .ResolveWith<ContributionTypeExtension>(x => GetIsExistingRelease(default!, default!, default));

        descriptor.Field(t => t.Discs)
                  .UseFiltering()
                  .UseSorting();

        descriptor.Field(t => t.HashItems)
                  .UseFiltering()
                  .UseSorting();
    }

    public static Task<bool> GetIsExistingRelease(
        [Parent] UserContribution parent,
        SqlServerDataContext database,
        CancellationToken cancellationToken) =>
        database.UserContributions.AnyAsync(contribution => contribution.Id == parent.Id && contribution.Target != null, cancellationToken);
}

public class ContributionDiscTypeExtension : EncodedIdTypeExtension<UserContributionDisc>
{
    protected override void Configure(IObjectTypeDescriptor<UserContributionDisc> descriptor)
    {
        base.Configure(descriptor);

        descriptor.Field(t => t.Items)
                  .UseFiltering()
                  .UseSorting();
    }
}

public class ContributionDiscItemTypeExtension : EncodedIdTypeExtension<UserContributionDiscItem>
{
    protected override void Configure(IObjectTypeDescriptor<UserContributionDiscItem> descriptor)
    {
        base.Configure(descriptor);

        descriptor.Field(t => t.Chapters)
                  .UseFiltering()
                  .UseSorting();

        descriptor.Field(t => t.AudioTracks)
                  .UseFiltering()
                  .UseSorting();

        descriptor.Field(t => t.SubtitleTracks)
                  .UseFiltering()
                  .UseSorting();

        descriptor.Field("filename")
                  .Type<NonNullType<StringType>>()
                  .ResolveWith<ContributionDiscItemTypeExtension>(x => GetFilename(default!, default!, default!, default));
    }

    public static async Task<string> GetFilename(
        [Parent] UserContributionDiscItem parent,
        SqlServerDataContext database,
        ClaimsPrincipal user,
        CancellationToken cancellationToken)
    {
        var loaded = await database.UserContributionDiscItems
            .AsNoTracking()
            .Include(i => i.Disc)
                .ThenInclude(d => d.UserContribution)
            .FirstOrDefaultAsync(i => i.Id == parent.Id, cancellationToken);

        if (loaded?.Disc?.UserContribution is null)
        {
            return string.Empty;
        }

        var overrides = await GetTemplateOverridesAsync(database, user, cancellationToken);
        var resolver = new FileNameTemplateResolver(overrides);
        var context = CreateNamingContext(loaded.Disc.UserContribution, loaded.Disc, loaded);
        return resolver.Format(loaded.Type, context);
    }

    private static async Task<IReadOnlyDictionary<string, string>> GetTemplateOverridesAsync(
        SqlServerDataContext database,
        ClaimsPrincipal user,
        CancellationToken cancellationToken)
    {
        var userId = user.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (string.IsNullOrWhiteSpace(userId))
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        var templates = await database.UserFileNameTemplates
            .AsNoTracking()
            .Where(t => t.UserId == userId)
            .ToListAsync(cancellationToken);

        return templates.ToDictionary(t => t.ItemType, t => t.Template, StringComparer.OrdinalIgnoreCase);
    }

    private static NamingContext CreateNamingContext(
        UserContribution contribution,
        UserContributionDisc disc,
        UserContributionDiscItem item)
    {
        string? title = string.IsNullOrWhiteSpace(contribution.Title) ? null : contribution.Title;
        string? year = string.IsNullOrWhiteSpace(contribution.Year) ? null : contribution.Year;

        string? tmdbId = string.Equals(contribution.ExternalProvider, "tmdb", StringComparison.OrdinalIgnoreCase)
            ? contribution.ExternalId
            : null;

        return new NamingContext
        {
            Title = title,
            Year = year,
            FullTitle = BuildFullTitle(title, year),
            Description = ResolveDescription(item, disc),
            Format = disc.Format,
            Resolution = ContributionDiscFormat.ResolveResolution(disc.Format),
            TmdbId = tmdbId,
            ImdbId = null,
            SeasonNumber = PadNumber(item.Season),
            EpisodeNumber = PadNumber(item.Episode),
            EpisodeName = string.Equals(item.Type, "Episode", StringComparison.OrdinalIgnoreCase) ? item.Name : null,
            ExtraType = item.Type,
        };
    }

    private static string? ResolveDescription(UserContributionDiscItem item, UserContributionDisc disc)
    {
        return !string.IsNullOrWhiteSpace(item.Name) ? item.Name : disc.Name;
    }

    private static string? BuildFullTitle(string? title, string? year)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(year))
        {
            return title;
        }

        return $"{title} ({year})";
    }

    private static string? PadNumber(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return int.TryParse(value, out var number)
            ? number.ToString("D2")
            : value;
    }
}

public class UserContributionAudioTrackTypeExtension : EncodedIdTypeExtension<UserContributionAudioTrack>
{
}

public class UserContributionSubtitleTrackTypeExtension : EncodedIdTypeExtension<UserContributionSubtitleTrack>
{
}

public class UserContributionChapterTypeExtension : EncodedIdTypeExtension<UserContributionChapter>
{
}

public class UserContributionDiscHashItemTypeExtension : EncodedIdTypeExtension<UserContributionDiscHashItem>
{
}

public class UserContributionBoxsetTypeExtension : EncodedIdTypeExtension<UserContributionBoxset>
{
    protected override void Configure(IObjectTypeDescriptor<UserContributionBoxset> descriptor)
    {
        base.Configure(descriptor);

        descriptor.Field(t => t.Members)
                  .UseFiltering()
                  .UseSorting();
    }
}

public class EncodedIdFilterConvention : FilterConvention
{
    protected override void Configure(IFilterConventionDescriptor descriptor)
    {
        descriptor.AddDefaults();

        // Allow filtering by encodedId on these types
        descriptor.BindRuntimeType<UserContribution, EncodedIdFilterType<UserContribution>>();
        descriptor.BindRuntimeType<UserContributionDisc, EncodedIdFilterType<UserContributionDisc>>();
        descriptor.BindRuntimeType<UserContributionDiscItem, EncodedIdFilterType<UserContributionDiscItem>>();
        descriptor.BindRuntimeType<UserContributionAudioTrack, EncodedIdFilterType<UserContributionAudioTrack>>();
        descriptor.BindRuntimeType<UserContributionSubtitleTrack, EncodedIdFilterType<UserContributionSubtitleTrack>>();
        descriptor.BindRuntimeType<UserContributionChapter, EncodedIdFilterType<UserContributionChapter>>();
        descriptor.BindRuntimeType<UserContributionDiscHashItem, EncodedIdFilterType<UserContributionDiscHashItem>>();
        descriptor.BindRuntimeType<UserContributionBoxset, EncodedIdFilterType<UserContributionBoxset>>();

        // Register the custom provider with encodedId handlers
        descriptor.Provider<EncodedIdQueryableFilterProvider>();
    }
}

public class EncodedIdQueryableFilterProvider : QueryableFilterProvider
{
    protected override void Configure(IFilterProviderDescriptor<QueryableFilterContext> descriptor)
    {
        descriptor.AddDefaultFieldHandlers();
        descriptor.AddFieldHandler<EncodedIdEqualsHandler>();
        descriptor.AddFieldHandler<EncodedIdNotEqualsHandler>();
        // TODO: More operations needed?
    }
}

public class EncodedIdFilterType<TEntity> : FilterInputType<TEntity>
    where TEntity : IHasId
{
    protected override void Configure(IFilterInputTypeDescriptor<TEntity> descriptor)
    {
        descriptor.BindFieldsImplicitly();
        descriptor.Field(t => t.Id)
                  .Name("encodedId")
                  .Type<EncodedIdOperationFilterInputType>();
    }
}

public class EncodedIdOperationFilterInputType : StringOperationFilterInputType
{
    protected override void Configure(IFilterInputTypeDescriptor descriptor)
    {
        descriptor.Operation(DefaultFilterOperations.Equals).Type<EncodedIdFilterScalarType>();
        descriptor.Operation(DefaultFilterOperations.NotEquals).Type<EncodedIdFilterScalarType>();
    }
}

public class EncodedIdEqualsHandler : QueryableStringOperationHandler
{
    private readonly IdEncoder encoder;

    public EncodedIdEqualsHandler(IdEncoder encoder, InputParser inputParser)
        : base(inputParser) => this.encoder = encoder;

    protected override int Operation => DefaultFilterOperations.Equals;

    public override bool CanHandle(
        ITypeCompletionContext context,
        IFilterInputTypeDefinition typeDefinition,
        IFilterFieldDefinition fieldDefinition)
        => fieldDefinition.Name == "encodedId";

    public override bool TryHandleOperation(QueryableFilterContext context, IFilterOperationField field, ObjectFieldNode node, [NotNullWhen(true)] out Expression? result)
    {
        return base.TryHandleOperation(context, field, node, out result);
    }

    public override Expression HandleOperation(
        QueryableFilterContext context,
        IFilterOperationField field,
        IValueNode value,
        object? parsedValue)
    {
        var id = encoder.Decode((string)parsedValue!);
        return BuildCompareExpression(context, Expression.Equal, id);
    }

    internal static Expression BuildCompareExpression(
        QueryableFilterContext context,
        Func<Expression, Expression, BinaryExpression> comparer,
        int id)
    {
        var instance = context.GetInstance();
        var property = Expression.Property(instance, "Id");
        var constant = Expression.Constant(id);
        return comparer(property, constant);
    }
}

public class EncodedIdNotEqualsHandler : QueryableStringOperationHandler
{
    private readonly IdEncoder encoder;

    public EncodedIdNotEqualsHandler(IdEncoder encoder, InputParser inputParser)
        : base(inputParser) => this.encoder = encoder;

    protected override int Operation => DefaultFilterOperations.NotEquals;

    public override bool CanHandle(
        ITypeCompletionContext context,
        IFilterInputTypeDefinition typeDefinition,
        IFilterFieldDefinition fieldDefinition)
        => fieldDefinition.Name == "encodedId";

    public override Expression HandleOperation(
        QueryableFilterContext context,
        IFilterOperationField field,
        IValueNode value,
        object? parsedValue)
    {
        var id = encoder.Decode((string)parsedValue!);
        return EncodedIdEqualsHandler.BuildCompareExpression(context, Expression.NotEqual, id);
    }
}

public class EncodedIdFilterScalarType : ScalarType<int, StringValueNode>
{
    private readonly IdEncoder encoder;

    public EncodedIdFilterScalarType(IdEncoder encoder)
        : base("EncodedIdFilter") => this.encoder = encoder;

    public override IValueNode ParseResult(object? resultValue)
    {
        return ParseValue(resultValue);
    }

    protected override int ParseLiteral(StringValueNode valueSyntax)
        => encoder.Decode(valueSyntax.Value);

    protected override StringValueNode ParseValue(int runtimeValue)
        => new StringValueNode(encoder.Encode(runtimeValue));
}

public class EncodedIdType : ScalarType<string, IntValueNode>
{
    private readonly IdEncoder encoder;

    public EncodedIdType(IdEncoder encoder) : base("EncodedId")
    {
        this.encoder = encoder ?? throw new ArgumentNullException(nameof(encoder));
    }

    public override IValueNode ParseResult(object? resultValue)
    {
        return ParseValue(resultValue);
    }

    protected override string ParseLiteral(IntValueNode valueSyntax)
    {
        return this.encoder.Encode(valueSyntax.ToInt32());
    }

    protected override IntValueNode ParseValue(string runtimeValue)
    {
        var id = this.encoder.Decode(runtimeValue);
        return new IntValueNode(id);
    }
}

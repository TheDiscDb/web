namespace TheDiscDb.Services.EditSuggestions;

using Microsoft.Extensions.DependencyInjection;
using TheDiscDb.Data.Changes;
using TheDiscDb.Data.Changes.Chapter;
using TheDiscDb.Data.Changes.DiscFields;
using TheDiscDb.Data.Changes.DiscItemFields;
using TheDiscDb.Data.Changes.ReleaseFields;
using TheDiscDb.Data.Changes.Track;
using TheDiscDb.Data.Changes.Partial;

/// <summary>
/// DI registration for the edit-suggestions / review-queue feature. Wires up the
/// <see cref="IChangeFactory"/> and every known <see cref="IChangeBuilder"/>.
/// New change types must be added here.
/// </summary>
public static class EditSuggestionsServiceCollectionExtensions
{
    public static IServiceCollection AddEditSuggestions(this IServiceCollection services)
    {
        services.AddSingleton<IChangeFactory, ChangeFactory>();
        services.AddSingleton<IChangeBuilder>(new ChangeBuilder<ReleasePartialUpdateDetails>(
            ReleasePartialUpdate.Key, (d, opts) => new ReleasePartialUpdate(d, opts)));
        services.AddSingleton<IChangeBuilder>(new ChangeBuilder<DiscPartialUpdateDetails>(
            DiscPartialUpdate.Key, (d, opts) => new DiscPartialUpdate(d, opts)));

        // Registered change types. Add a line per new IChange implementation.
        services.AddSingleton<IChangeBuilder>(new ChangeBuilder<ReleaseFieldsDetails>(
            ReleaseFieldsUpdate.Key,
            (d, opts) => new ReleaseFieldsUpdate(d, opts)));
        services.AddSingleton<IChangeBuilder>(new ChangeBuilder<DiscFieldsDetails>(
            DiscFieldsUpdate.Key,
            (d, opts) => new DiscFieldsUpdate(d, opts)));
        services.AddSingleton<IChangeBuilder>(new ChangeBuilder<DiscItemFieldsDetails>(
            DiscItemFieldsUpdate.Key,
            (d, opts) => new DiscItemFieldsUpdate(d, opts)));
        services.AddSingleton<IChangeBuilder>(new ChangeBuilder<ChapterDetails>(
            ChapterUpdate.Key,
            (d, opts) => new ChapterUpdate(d, opts)));
        services.AddSingleton<IChangeBuilder>(new ChangeBuilder<TrackFieldsDetails>(
            TrackFieldsUpdate.Key,
            (d, opts) => new TrackFieldsUpdate(d, opts)));

        // Add types
        services.AddSingleton<IChangeBuilder>(new ChangeBuilder<ChapterDetails>(
            ChapterAdd.Key,
            (d, opts) => new ChapterAdd(d, opts)));
        services.AddSingleton<IChangeBuilder>(new ChangeBuilder<DiscItemFieldsDetails>(
            DiscItemAdd.Key,
            (d, opts) => new DiscItemAdd(d, opts)));
        services.AddSingleton<IChangeBuilder>(new ChangeBuilder<TrackFieldsDetails>(
            TrackAdd.Key,
            (d, opts) => new TrackAdd(d, opts)));

        // Delete types
        services.AddSingleton<IChangeBuilder>(new ChangeBuilder<ChapterDeleteDetails>(
            ChapterDelete.Key,
            (d, opts) => new ChapterDelete(d, opts)));
        services.AddSingleton<IChangeBuilder>(new ChangeBuilder<DiscItemDeleteDetails>(
            DiscItemDelete.Key,
            (d, opts) => new DiscItemDelete(d, opts)));
        services.AddSingleton<IChangeBuilder>(new ChangeBuilder<TrackDeleteDetails>(
            TrackDelete.Key,
            (d, opts) => new TrackDelete(d, opts)));

        // Application services.
        services.AddScoped<IEditSuggestionHistoryService, EditSuggestionHistoryService>();
        services.AddScoped<IEditSuggestionRecipientResolver, EditSuggestionRecipientResolver>();
        services.AddScoped<IEditSuggestionService, EditSuggestionService>();
        services.AddScoped<IDiscPendingSuggestionService, DiscPendingSuggestionService>();
        services.AddScoped<IEditSuggestionReviewService, EditSuggestionReviewService>();
        services.AddScoped<IEditSuggestionBulkReviewService, EditSuggestionBulkReviewService>();
        services.AddScoped<IEditSuggestionSyncService, EditSuggestionSyncService>();
        services.AddScoped<TheDiscDb.Services.DiscId.IDiscIdBackfillService, TheDiscDb.Services.DiscId.DiscIdBackfillService>();

        return services;
    }
}
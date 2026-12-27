using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using TheDiscDb.Data.Changes.DiscFields;
using TheDiscDb.Web.Data;

namespace TheDiscDb.Services.Admin;

public sealed record AdminReviewFilter(string? UserId = null, EditSuggestionStatus? Status = null, bool Conflicts = false)
{
    public string ListUrl => AddFilters(Conflicts ? "/admin/changes/conflicted" : "/admin/changes");
    public string DetailUrl(int id) => AddFilters($"/admin/changes/{id}");

    private string AddFilters(string path)
    {
        var values = new Dictionary<string, string?>();
        if (!string.IsNullOrEmpty(UserId)) values["userId"] = UserId;
        if (Status != null) values["status"] = Status.ToString();
        if (Conflicts && !path.EndsWith("/conflicted")) values["queue"] = "conflicted";
        return QueryHelpers.AddQueryString(path, values);
    }
}

public sealed class AdminReviewQueue(IDbContextFactory<SqlServerDataContext> factory)
{
    public async Task<List<EditSuggestion>> LoadAsync(AdminReviewFilter filter)
    {
        await using var db = await factory.CreateDbContextAsync();
        var query = db.EditSuggestions.AsNoTracking().Include(s => s.Changes).AsQueryable();
        if (!string.IsNullOrEmpty(filter.UserId)) query = query.Where(s => s.UserId == filter.UserId);
        if (filter.Status is { } status)
            query = query.Where(s => s.Status == status);
        else
            query = query.Where(s => s.Status == EditSuggestionStatus.Pending ||
                s.Status == EditSuggestionStatus.InReview || s.Status == EditSuggestionStatus.PartiallyApproved ||
                s.Status == EditSuggestionStatus.Conflicted);
        var items = await query.OrderBy(s => s.Created).ThenBy(s => s.Id).ToListAsync();
        return items.Where(item => InQueue(item, filter.Conflicts)).ToList();
    }

    public static bool InQueue(EditSuggestion suggestion, bool conflicts)
    {
        var discIdConflicts = suggestion.Changes.Where(IsDiscIdConflict).ToList();
        if (conflicts) return discIdConflicts.Count > 0;
        return discIdConflicts.Count == 0 || suggestion.Changes.Any(change =>
            change.Status is EditSuggestionChangeStatus.Pending or EditSuggestionChangeStatus.Conflicted &&
            !IsDiscIdConflict(change));
    }

    public static bool IsDiscIdConflict(EditSuggestionChange change)
    {
        if (change.Status != EditSuggestionChangeStatus.Conflicted || change.Type != DiscFieldsUpdate.Key ||
            change.ConflictReason?.Contains("Disc ID", StringComparison.OrdinalIgnoreCase) != true)
            return false;
        try
        {
            var details = JsonSerializer.Deserialize<DiscFieldsDetails>(change.ProposedJson, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            return !string.IsNullOrEmpty(details?.GlobalDiscId);
        }
        catch (JsonException)
        {
            // An invalid payload remains in the ordinary queue for individual review.
            return false;
        }
    }

    public static ReviewNeighbors Neighbors(IEnumerable<EditSuggestion> items, EditSuggestion current)
    {
        var active = items.Where(item => item.Status.IsReviewable() && item.Id != current.Id)
            .OrderBy(item => item.Created).ThenBy(item => item.Id).ToList();
        return new(
            active.LastOrDefault(item => Compare(item, current) < 0)?.Id,
            active.FirstOrDefault(item => Compare(item, current) > 0)?.Id);
    }

    private static int Compare(EditSuggestion left, EditSuggestion right)
    {
        var order = left.Created.CompareTo(right.Created);
        return order != 0 ? order : left.Id.CompareTo(right.Id);
    }
}

public sealed record ReviewNeighbors(int? PreviousId, int? NextId);

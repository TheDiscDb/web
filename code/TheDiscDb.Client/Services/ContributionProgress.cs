using System.Net.Http.Json;

namespace TheDiscDb.Client.Services;

public record ContributionWorkItem(string EncodedId, bool IsBoxset, string Name, int Priority, DateTimeOffset Created)
{
    public string DetailUrl => IsBoxset ? $"/contribution/boxset/{EncodedId}" : $"/contribution/{EncodedId}";
    public string ChatUrl => $"{this.DetailUrl}/messages";
    public string ReviewUrl => $"{this.DetailUrl}/review";
    public string StatusLabel => this.Priority == 0 ? "Needs changes" : "Draft";
    public string Recommendation => this.Priority switch
    {
        0 => "Changes were requested. Read the conversation and continue editing.",
        1 => "You have already added disc work. Continue identifying the contents and finish the submission.",
        2 => "Continue the release you started. Add your first disc.",
        _ => "Return to your unfinished release."
    };
}

public record ContributionProgress(int Revisions, int Pending, IReadOnlyList<ContributionWorkItem> Items, bool HasMore)
{
    public string DismissalScope { get; init; } = "";
    public string WorkVersion { get; init; } = "";
    public static ContributionProgress Empty { get; } = new(0, 0, [], false);
    public string Summary => string.Join(" and ", new[]
    {
        this.Revisions > 0 ? $"{this.Revisions} item{(this.Revisions == 1 ? "" : "s")} needing revision" : null,
        this.Pending > 0 ? $"{this.Pending} pending item{(this.Pending == 1 ? "" : "s")} to complete" : null
    }.Where(s => s != null));
}

public record ContributorCapabilities(bool ShowBeginnerGuidance);

public class SubmissionChecklist
{
    public bool IdentityConfirmed { get; set; }
    public bool? AllDiscsIncluded { get; set; }
    public bool? ExtrasReviewed { get; set; }
    public string DiscExplanation { get; set; } = "";
    public string ExtrasExplanation { get; set; } = "";
}

public interface IContributionProgressService
{
    Task<ContributionProgress> GetAsync(int page = 0, CancellationToken cancellationToken = default);
    Task<ContributorCapabilities> GetCapabilitiesAsync(CancellationToken cancellationToken = default);
    Task<bool> NeedsRevisionAsync(string id, bool isBoxset, CancellationToken cancellationToken = default);
}

public class BrowserContributionProgressService(HttpClient http) : IContributionProgressService
{
    public async Task<ContributionProgress> GetAsync(int page = 0, CancellationToken cancellationToken = default) =>
        await http.GetFromJsonAsync<ContributionProgress>($"api/contribution-progress?page={page}", cancellationToken) ?? ContributionProgress.Empty;
    public async Task<ContributorCapabilities> GetCapabilitiesAsync(CancellationToken cancellationToken = default) =>
        await http.GetFromJsonAsync<ContributorCapabilities>("api/contribution-progress/capabilities", cancellationToken) ?? new(true);
    public async Task<bool> NeedsRevisionAsync(string id, bool isBoxset, CancellationToken cancellationToken = default) =>
        await http.GetFromJsonAsync<bool>($"api/contribution-progress/revision/{Uri.EscapeDataString(id)}?isBoxset={isBoxset}", cancellationToken);
}
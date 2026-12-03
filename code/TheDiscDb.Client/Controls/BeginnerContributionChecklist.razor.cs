using Microsoft.AspNetCore.Components;
using TheDiscDb.Client.Services;

namespace TheDiscDb.Client.Controls;

public partial class BeginnerContributionChecklist
{
    [Parameter, EditorRequired] public SubmissionChecklist Value { get; set; } = new();
    [Parameter] public EventCallback<SubmissionChecklist> ValueChanged { get; set; }
    [Parameter] public string DetailUrl { get; set; } = "/contribute/my";
    private SubmissionChecklist answers = new();
    protected override void OnParametersSet() => this.answers = new()
    {
        IdentityConfirmed = this.Value.IdentityConfirmed,
        AllDiscsIncluded = this.Value.AllDiscsIncluded,
        ExtrasReviewed = this.Value.ExtrasReviewed,
        DiscExplanation = this.Value.DiscExplanation,
        ExtrasExplanation = this.Value.ExtrasExplanation
    };
    private static string Answer(bool? value) => value == null ? "" : value.Value ? "yes" : "no";
    private async Task SetIdentity(ChangeEventArgs e) { this.answers.IdentityConfirmed = e.Value is true; await this.Notify(); }
    private async Task SetDiscs(ChangeEventArgs e) { this.answers.AllDiscsIncluded = Parse(e); await this.Notify(); }
    private async Task SetExtras(ChangeEventArgs e) { this.answers.ExtrasReviewed = Parse(e); await this.Notify(); }
    private async Task SetDiscExplanation(ChangeEventArgs e) { this.answers.DiscExplanation = e.Value?.ToString() ?? ""; await this.Notify(); }
    private async Task SetExtrasExplanation(ChangeEventArgs e) { this.answers.ExtrasExplanation = e.Value?.ToString() ?? ""; await this.Notify(); }
    private static bool? Parse(ChangeEventArgs e) => e.Value?.ToString() switch { "yes" => true, "no" => false, _ => null };
    private Task Notify() => this.ValueChanged.InvokeAsync(this.answers);
}
using System;

namespace TheDiscDb.Web.Data;

public class ContributionSubmissionReview
{
    public int Id { get; set; }
    public int ContributionId { get; set; }
    public UserContribution Contribution { get; set; } = null!;
    public string UserId { get; set; } = "";
    public DateTimeOffset Created { get; set; }
    public DateTimeOffset? SubmittedAt { get; set; }
    public int Version { get; set; } = 1;
    public bool IdentityConfirmed { get; set; }
    public bool AllDiscsIncluded { get; set; }
    public bool ExtrasReviewed { get; set; }
    public string DiscExplanation { get; set; } = "";
    public string ExtrasExplanation { get; set; } = "";
    public string ContentSignature { get; set; } = "";
}

public class ContributorPolicyAudit
{
    public int Id { get; set; }
    public string UserId { get; set; } = "";
    public string ActorId { get; set; } = "";
    public DateTimeOffset Created { get; set; }
    public string Description { get; set; } = "";
}
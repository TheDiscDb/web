namespace TheDiscDb.Web.Data;

public class UserContributionTarget
{
    public int UserContributionId { get; set; }
    public string MediaType { get; set; } = string.Empty;
    public string MediaSlug { get; set; } = string.Empty;
    public string ReleaseSlug { get; set; } = string.Empty;
}

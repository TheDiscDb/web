namespace TheDiscDb.Web.Data;

using Microsoft.AspNetCore.Identity;

public class TheDiscDbUser : IdentityUser
{
    public ContributionRank ContributionRank { get; set; }
}

namespace TheDiscDb.Affiliate;

using Microsoft.Extensions.Options;

public sealed class GruvLinkOptions
{
    public bool Enabled { get; set; }
}

public sealed class GruvLinkAvailability
{
    private readonly bool enabled;

    public GruvLinkAvailability(IOptions<GruvLinkOptions> options, ILogger<GruvLinkAvailability> logger)
    {
        this.enabled = options.Value.Enabled;
        if (this.enabled && !HasProvider)
        {
            logger.LogWarning("Gruv links are enabled, but no affiliate provider is implemented; links will remain hidden.");
        }
    }

    // A replacement provider must be implemented before links can be made available.
    public bool IsAvailable => this.enabled && HasProvider;

    private static bool HasProvider => false;

    public string? CreateAffiliateUrl(string providerUrl) => null;
}

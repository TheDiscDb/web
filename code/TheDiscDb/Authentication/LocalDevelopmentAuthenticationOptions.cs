using System.Net;
using System.Security.Cryptography;
using System.Text;
using Path = System.IO.Path;

namespace TheDiscDb.Web.Authentication;

public sealed record LocalDevelopmentAuthenticationOptions
{
    public const string SectionName = "Authentication:LocalDevelopment";
    public const string SessionClaim = "thediscdb:local-development";

    public bool Enabled { get; init; }
    public string WorktreeId { get; init; } = "";

    public static LocalDevelopmentAuthenticationOptions Create(IConfiguration configuration, IHostEnvironment environment)
    {
        var enabled = configuration.GetValue<bool>($"{SectionName}:Enabled");
        if (enabled && !environment.IsDevelopment())
        {
            throw new InvalidOperationException("Local development sign-in can only be enabled in Development.");
        }

        var root = Path.GetFullPath(environment.ContentRootPath).TrimEnd(Path.DirectorySeparatorChar);
        if (OperatingSystem.IsWindows())
        {
            root = root.ToUpperInvariant();
        }

        return new()
        {
            Enabled = enabled,
            WorktreeId = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(root)))[..16]
        };
    }

    public bool Allows(HttpContext context, IHostEnvironment environment)
    {
        var address = context.Connection.RemoteIpAddress;
        if (address?.IsIPv4MappedToIPv6 == true)
        {
            address = address.MapToIPv4();
        }

        var host = context.Request.Host.Host.Trim('[', ']');
        var localHost = host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || (IPAddress.TryParse(host, out var hostAddress) && IPAddress.IsLoopback(hostAddress));

        return Enabled && environment.IsDevelopment()
            && address is not null && IPAddress.IsLoopback(address) && localHost;
    }
}

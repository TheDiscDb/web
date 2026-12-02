using System.Net;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TheDiscDb.Web.Authentication;
using TheDiscDb.Web.Data;

namespace TheDiscDb.UnitTests.Server.Authentication;

public class LocalDevelopmentAuthenticationTests
{
    [Test]
    [Arguments("Production")]
    [Arguments("Staging")]
    public async Task Enabled_OutsideDevelopment_Throws(string environment)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [$"{LocalDevelopmentAuthenticationOptions.SectionName}:Enabled"] = "true"
        });

        await Assert.That(() => LocalDevelopmentAuthenticationOptions.Create(builder.Configuration, builder.Environment))
            .Throws<InvalidOperationException>();
    }

    [Test]
    [Arguments("127.0.0.1", "localhost", true)]
    [Arguments("::1", "[::1]", true)]
    [Arguments("::ffff:127.0.0.1", "127.0.0.1", true)]
    [Arguments("203.0.113.1", "localhost", false)]
    [Arguments("127.0.0.1", "example.com", false)]
    [Arguments(null, "localhost", false)]
    public async Task Locality_RequiresLoopbackPeerAndHost(string? peer, string host, bool expected)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Development });
        var options = new LocalDevelopmentAuthenticationOptions { Enabled = true };
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = peer is null ? null : IPAddress.Parse(peer);
        context.Request.Host = new HostString(host);
        context.Request.Headers["X-Forwarded-For"] = "127.0.0.1";

        await Assert.That(options.Allows(context, builder.Environment)).IsEqualTo(expected);
    }

    [Test]
    public async Task ExplicitSignIn_UsesPersistedUsersAndExactRoles_AndLogoutRestoresAnonymous()
    {
        await using var host = await TestHost.StartAsync();
        await Assert.That((await host.Client.GetAsync("/whoami")).StatusCode).IsEqualTo(HttpStatusCode.Redirect);

        var response = await host.LoginAsync("contributor", "/whoami");
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.Redirect);
        await Assert.That(response.Headers.Location?.OriginalString).IsEqualTo("/whoami");
        var contributorCookie = GetCookie(response, ".TheDiscDb.LocalDevelopment.");
        await Assert.That(response.Headers.GetValues("Set-Cookie").Any(value =>
            value.StartsWith(".TheDiscDb.LocalDevelopment.") && value.Contains("secure", StringComparison.OrdinalIgnoreCase))).IsTrue();

        var who = await host.GetAsync("/whoami", contributorCookie);
        await Assert.That(await who.Content.ReadAsStringAsync()).IsEqualTo("local-development-contributor");
        await Assert.That((await host.GetAsync("/admin-test", contributorCookie)).StatusCode).IsEqualTo(HttpStatusCode.Redirect);

        using (var scope = host.App.Services.CreateScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<LocalDevelopmentSignIn>();
            var first = await service.GetOrCreateUserAsync("contributor");
            var second = await service.GetOrCreateUserAsync("contributor");
            var users = scope.ServiceProvider.GetRequiredService<UserManager<TheDiscDbUser>>();
            await Assert.That(first.Id).IsEqualTo(second.Id);
            await Assert.That((await users.GetRolesAsync(second)).Single()).IsEqualTo(DefaultRoles.Contributor);
            await Assert.That(await users.HasPasswordAsync(second)).IsFalse();
        }

        var adminResponse = await host.LoginAsync("administrator");
        var adminCookie = GetCookie(adminResponse, ".TheDiscDb.LocalDevelopment.");
        await Assert.That((await host.GetAsync("/admin-test", adminCookie)).StatusCode).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(await (await host.GetAsync("/whoami", adminCookie)).Content.ReadAsStringAsync())
            .IsEqualTo("local-development-administrator");

        using var logout = new HttpRequestMessage(HttpMethod.Post, "/Account/Logout")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["returnUrl"] = "" })
        };
        logout.Headers.Add("Cookie", adminCookie);
        var logoutResponse = await host.Client.SendAsync(logout);
        await Assert.That(logoutResponse.Headers.GetValues("Set-Cookie").Any(value =>
            value.StartsWith(".TheDiscDb.LocalDevelopment.") && value.Contains("expires=", StringComparison.OrdinalIgnoreCase))).IsTrue();
        await Assert.That((await host.Client.GetAsync("/whoami")).StatusCode).IsEqualTo(HttpStatusCode.Redirect);
    }

    [Test]
    public async Task LocalEndpoint_RejectsMissingAntiforgeryUnknownPersonaExternalRedirectAndNonlocalHost()
    {
        await using var host = await TestHost.StartAsync();
        using var missingToken = await host.Client.PostAsync("/Account/LocalLogin",
            new FormUrlEncodedContent(new Dictionary<string, string> { ["persona"] = "administrator" }));
        await Assert.That(missingToken.StatusCode).IsEqualTo(HttpStatusCode.BadRequest);
        await Assert.That((await host.LoginAsync("unknown")).StatusCode).IsEqualTo(HttpStatusCode.BadRequest);
        await Assert.That((await host.LoginAsync("contributor", "https://example.com")).StatusCode).IsEqualTo(HttpStatusCode.BadRequest);
        await Assert.That((await host.LoginAsync("contributor", "//example.com")).StatusCode).IsEqualTo(HttpStatusCode.BadRequest);
        await Assert.That((await host.LoginAsync("contributor", hostName: "example.com")).StatusCode).IsEqualTo(HttpStatusCode.Forbidden);
        using var scope = host.App.Services.CreateScope();
        await Assert.That(await scope.ServiceProvider.GetRequiredService<SqlServerDataContext>().Users.CountAsync()).IsEqualTo(0);
    }

    [Test]
    public async Task SyntheticCookie_IsRejectedByOtherWorktreeDisabledModeAndNonlocalHost()
    {
        await using var host = await TestHost.StartAsync();
        var login = await host.LoginAsync("contributor");
        var cookie = GetCookie(login, ".TheDiscDb.LocalDevelopment.");
        await using var other = await TestHost.StartAsync(worktree: "other");
        await using var disabled = await TestHost.StartAsync(enabled: false);
        await using var production = await TestHost.StartAsync(enabled: false, environment: Environments.Production);

        var value = cookie[(cookie.IndexOf('=') + 1)..];
        await Assert.That((await other.GetAsync("/whoami", $".TheDiscDb.LocalDevelopment.other={value}")).StatusCode)
            .IsEqualTo(HttpStatusCode.Redirect);
        await Assert.That((await disabled.GetAsync("/whoami", $".AspNetCore.Identity.Application={value}")).StatusCode)
            .IsEqualTo(HttpStatusCode.Redirect);
        await Assert.That((await production.GetAsync("/whoami", $".AspNetCore.Identity.Application={value}")).StatusCode)
            .IsEqualTo(HttpStatusCode.Redirect);
        await Assert.That((await host.GetAsync("/whoami", cookie, "example.com")).StatusCode).IsEqualTo(HttpStatusCode.Redirect);
        await Assert.That((await disabled.Client.PostAsync("/Account/LocalLogin", new FormUrlEncodedContent([]))).StatusCode)
            .IsEqualTo(HttpStatusCode.NotFound);
    }

    [Test]
    public async Task SecurityStampRenewal_PreservesLocalBoundaryAndStampRevocation()
    {
        await using var host = await TestHost.StartAsync(validateStampEveryRequest: true);
        var cookie = GetCookie(await host.LoginAsync("contributor"), ".TheDiscDb.LocalDevelopment.");
        var renewed = await host.GetAsync("/whoami", cookie);
        await Assert.That(renewed.StatusCode).IsEqualTo(HttpStatusCode.OK);
        var renewedCookie = GetCookie(renewed, ".TheDiscDb.LocalDevelopment.");
        await Assert.That((await host.GetAsync("/whoami", renewedCookie, "example.com")).StatusCode).IsEqualTo(HttpStatusCode.Redirect);

        using var scope = host.App.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<TheDiscDbUser>>();
        var user = await users.FindByIdAsync("local-development-contributor");
        await Assert.That((await users.UpdateSecurityStampAsync(user!)).Succeeded).IsTrue();
        await Assert.That((await host.GetAsync("/whoami", renewedCookie)).StatusCode).IsEqualTo(HttpStatusCode.Redirect);
    }

    [Test]
    public async Task ReservedUsernameCollision_DoesNotGrantPrivileges()
    {
        await using var host = await TestHost.StartAsync();
        using var scope = host.App.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<TheDiscDbUser>>();
        var realUser = new TheDiscDbUser { UserName = "local-development-administrator", Email = "existing@example.invalid" };
        await Assert.That((await users.CreateAsync(realUser)).Succeeded).IsTrue();

        var service = scope.ServiceProvider.GetRequiredService<LocalDevelopmentSignIn>();
        await Assert.That(async () => await service.GetOrCreateUserAsync("administrator")).Throws<InvalidOperationException>();
        await Assert.That((await users.GetRolesAsync(realUser)).Count).IsEqualTo(0);
    }

    private static string GetCookie(HttpResponseMessage response, string prefix) =>
        response.Headers.GetValues("Set-Cookie").Single(value => value.StartsWith(prefix, StringComparison.Ordinal)).Split(';')[0];

    private sealed class TestHost(WebApplication app, HttpClient client) : IAsyncDisposable
    {
        public WebApplication App { get; } = app;
        public HttpClient Client { get; } = client;

        public static async Task<TestHost> StartAsync(
            bool enabled = true,
            string worktree = "test",
            string environment = "Development",
            bool validateStampEveryRequest = false)
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                EnvironmentName = environment,
                ApplicationName = typeof(LocalDevelopmentSignIn).Assembly.GetName().Name
            });
            builder.Logging.ClearProviders();
            builder.WebHost.ConfigureKestrel(server => server.Listen(IPAddress.Loopback, 0));
            var databaseName = Guid.NewGuid().ToString();
            builder.Services.AddDbContext<SqlServerDataContext>(options => options.UseInMemoryDatabase(databaseName));
            builder.Services.AddIdentity<TheDiscDbUser, IdentityRole>()
                .AddEntityFrameworkStores<SqlServerDataContext>().AddDefaultTokenProviders();
            if (validateStampEveryRequest)
            {
                builder.Services.Configure<SecurityStampValidatorOptions>(options => options.ValidationInterval = TimeSpan.Zero);
            }
            builder.Services.AddAuthorization();
            builder.Services.AddAntiforgery();
            LocalDevelopmentSignIn.Register(builder.Services, new LocalDevelopmentAuthenticationOptions
            {
                Enabled = enabled,
                WorktreeId = worktree
            });
            var app = builder.Build();
            app.UseAuthentication();
            app.UseAuthorization();
            app.UseAntiforgery();
            app.MapAdditionalIdentityEndpoints();
            app.MapGet("/token", (HttpContext context, IAntiforgery antiforgery) =>
                antiforgery.GetAndStoreTokens(context).RequestToken!);
            app.MapGet("/whoami", (HttpContext context) => context.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)!.Value)
                .RequireAuthorization();
            app.MapGet("/admin-test", () => "admin").RequireAuthorization(policy => policy.RequireRole(DefaultRoles.Administrator));
            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
            {
                BaseAddress = new Uri(address)
            };
            return new(app, client);
        }

        public async Task<HttpResponseMessage> LoginAsync(string persona, string returnUrl = "/", string? hostName = null)
        {
            var token = await Client.GetAsync("/token");
            var antiCookie = GetCookie(token, ".AspNetCore.Antiforgery.");
            using var request = new HttpRequestMessage(HttpMethod.Post, "/Account/LocalLogin")
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["persona"] = persona,
                    ["returnUrl"] = returnUrl,
                    ["__RequestVerificationToken"] = await token.Content.ReadAsStringAsync()
                })
            };
            request.Headers.Add("Cookie", antiCookie);
            request.Headers.Host = hostName;
            return await Client.SendAsync(request);
        }

        public async Task<HttpResponseMessage> GetAsync(string path, string cookie, string? hostName = null)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.Add("Cookie", cookie);
            request.Headers.Host = hostName;
            return await Client.SendAsync(request);
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await App.DisposeAsync();
        }
    }
}

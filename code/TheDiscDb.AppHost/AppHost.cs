using System.Security.Cryptography;

var builder = DistributedApplication.CreateBuilder(args);

var adminApiKey = ResolveApiKey(builder, "AdminApiKey", ".admin-apikey");
var publicApiKey = ResolveApiKey(builder, "PublicApiKey", ".public-apikey");

var syncfusionLicenseKey = builder.Configuration["Syncfusion:LicenseKey"];
var localAuthenticationEnabled = builder.Configuration["Authentication:LocalDevelopment:Enabled"];

var useExternalSql = string.Equals(builder.Configuration["UseExternalSql"], "true", StringComparison.OrdinalIgnoreCase);

var blobs = builder.AddAzureStorage("storage").RunAsEmulator(
                     azurite =>
                     {
                         azurite.WithContainerName("thediscdb-storage");
                         azurite.WithLifetime(ContainerLifetime.Persistent);
                         azurite.WithDataVolume("thediscdb-storage-data");
                     })
    .AddBlobs("blobs");

var dataDirectoryRoot = ResolveRequiredPath(builder, "DataDirectoryRoot");

var migrations = builder.AddDotnetProject("migrations", Path.Combine("..", "TheDiscDb.DatabaseMigration", "TheDiscDb.DatabaseMigration.csproj"))
    .WithReference(blobs)
    .WaitFor(blobs)
    .WithEnvironment("DatabaseMigration__DataDirectoryRoot", dataDirectoryRoot)
    .WithEnvironment("DataImporter__DataRepositoryPath", dataDirectoryRoot)
    .WithEnvironment("GraphQL__ApiKeyAuthentication__AdminApiKey", adminApiKey)
    .WithEnvironment("GraphQL__ApiKeyAuthentication__PublicApiKey", publicApiKey);

var backend = builder.AddDotnetProject("thediscdb-web", Path.Combine("..", "TheDiscDb", "TheDiscDb.csproj"))
    .WithEndpoint("https", e => { e.Port = 7443; e.IsProxied = false; })
    .WithExternalHttpEndpoints()
    .WithReference(blobs)
    .WithReference(migrations)
    .WaitFor(migrations)
    .WithChildRelationship(migrations)
    .WithEnvironment("GraphQL__ApiKeyAuthentication__ApiKey", adminApiKey)
    .WithEnvironment("GraphQL__ApiKeyAuthentication__PublicApiKey", publicApiKey)
    .WithEnvironment("Syncfusion__LicenseKey", syncfusionLicenseKey);

if (localAuthenticationEnabled is not null)
{
    backend.WithEnvironment("Authentication__LocalDevelopment__Enabled", localAuthenticationEnabled);
}

if (useExternalSql)
{
    var db = builder.AddConnectionString("thediscdb");
    migrations.WithReference(db);
    backend.WithReference(db);
}
else
{
    var sql = builder.AddAzureSqlServer("sql")
        .RunAsContainer(o =>
        {
            o.WithContainerName("thediscdb-sql");
            o.WithLifetime(ContainerLifetime.Persistent);
            o.WithDataVolume("thediscdb-sql-data");
        });
    var db = sql.AddDatabase("thediscdb");
    migrations.WithReference(db).WaitFor(db);
    backend.WithReference(db);
}

builder.Build().Run();

static string ResolveRequiredPath(IDistributedApplicationBuilder builder, string key)
{
    var configuredPath = builder.Configuration[key];
    if (string.IsNullOrWhiteSpace(configuredPath))
    {
        throw new InvalidOperationException(
            $"Missing required AppHost configuration '{key}'. Set it in appsettings, environment variables, or user-secrets.");
    }

    if (Path.IsPathRooted(configuredPath))
    {
        return Path.GetFullPath(configuredPath);
    }

    return Path.GetFullPath(Path.Combine(builder.AppHostDirectory, configuredPath));
}

static string ResolveApiKey(IDistributedApplicationBuilder builder, string configKey, string fileName)
{
    var configured = builder.Configuration[$"GraphQL:ApiKeyAuthentication:{configKey}"];
    if (!string.IsNullOrEmpty(configured))
    {
        return configured;
    }

    var keyFilePath = Path.Combine(builder.AppHostDirectory, fileName);
    if (File.Exists(keyFilePath))
    {
        var existing = File.ReadAllText(keyFilePath).Trim();
        if (!string.IsNullOrEmpty(existing))
        {
            return existing;
        }
    }

    var keyBytes = RandomNumberGenerator.GetBytes(32);
    var newKey = Convert.ToBase64String(keyBytes)
        .Replace("+", "-")
        .Replace("/", "_")
        .TrimEnd('=');

    File.WriteAllText(keyFilePath, newKey);
    return newKey;
}

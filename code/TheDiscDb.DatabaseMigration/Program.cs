using Fantastic.FileSystem;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TheDiscDb.Data.Import;
using TheDiscDb.DatabaseMigration;
using TheDiscDb.Web.Data;

var builder = Host.CreateApplicationBuilder(args);

builder.AddServiceDefaults();

var seedingHealthCheck = new SeedingHealthCheck();
builder.Services.AddSingleton(seedingHealthCheck);
builder.Services.AddHealthChecks()
    .AddCheck("seeding", seedingHealthCheck);

builder.Services.AddHostedService<Worker>();

builder.Services.AddOpenTelemetry()
    .WithTracing(tracing => tracing.AddSource(Worker.ActivitySourceName));

// Import middlewares are singletons that create their own contexts from the factory;
// Identity and the Worker use the scoped context.
builder.Services.AddPooledDbContextFactory<SqlServerDataContext>(options =>
{
    options.UseSqlServer(builder.Configuration.GetConnectionString("thediscdb"), x =>
    {
        x.MigrationsAssembly("TheDiscDb.DatabaseMigration");
    });
});
builder.EnrichSqlServerDbContext<SqlServerDataContext>();
builder.Services.AddScoped<SqlServerDataContext>(p => p.GetRequiredService<IDbContextFactory<SqlServerDataContext>>().CreateDbContext());

builder.Services.AddIdentity<TheDiscDbUser, IdentityRole>()
    .AddEntityFrameworkStores<SqlServerDataContext>()
    .AddDefaultTokenProviders();

builder.AddAzureBlobServiceClient("blobs");
builder.Services.Configure<BlobStorageOptions>(builder.Configuration.GetSection("BlobStorage"));
builder.Services.AddSingleton<IStaticAssetStore, BlobStorageStaticAssetStore>();

builder.Services.AddHttpClient();
builder.Services.AddSingleton<IFileSystem, PhysicalFileSystem>();

builder.Services.Configure<DataImporterOptions>(builder.Configuration.GetSection("DataImporter"));
builder.Services.AddImportPipeline(includeSearchIndex: false);

builder.Services.Configure<DatabaseMigrationOptions>(builder.Configuration.GetSection("DatabaseMigration"));
builder.Services.AddScoped<DataSeeder>();
builder.Services.AddScoped<BlobSyncService>();

var host = builder.Build();
host.Run();

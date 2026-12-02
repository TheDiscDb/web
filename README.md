# TheDiscDB.com

Welcome to the official repository for [thediscdb.com](https://thediscdb.com) � a web-based cataloging tool designed to document the contents of physical movie discs (Blu-ray, UHD, and DVD). Built to complement [MakeMKV](https://makemkv.com), this site helps users identify and organize disc titles, chapters, and metadata.

---

## Local Development Setup

To run the site locally, you'll need the following tools installed:

### Prerequisites

- [Docker Desktop](https://www.docker.com/products/docker-desktop/) configured to run Linux containers
- [Visual Studio 2022+](https://visualstudio.microsoft.com/) with ASP.NET and container development workloads
- [.NET SDK 10.0](https://dotnet.microsoft.com/en-us/download)

### Getting Started

1. **Clone the repositories**  
   ```
   git clone https://github.com/TheDiscDb/web.git
   git clone https://github.com/TheDiscDb/data.git
   ```
   The data repository is used to seed the local database with items

2. **Configure Database Migration** 

	Edit `/code/TheDiscDb.DatabaseMigration/appsettings.json` with the path to your cloned data repo above. You can also the `MaxItemsToImportPerMediaType` to change the number of items that are seeded in the database. Note: Larger numbers will cause the site to startup to take longer the first time

3. Open `/code/TheDiscDb.sln` in Visual Studio
4. With the `TheDiscDb.AppHost` project set as the startup project - start the project in Visual Studio. The first time you run it may take a while to start up while Aspire downloads containers and the database is seeded.

**TODO: Provide a command line only way to clone and run the site**

### Local development sign-in

To test contributions and admin scenarios without GitHub OAuth callback/port setup,
explicitly enable local sign-in for an Aspire launch in PowerShell:

```powershell
Set-Location code\TheDiscDb.AppHost
$env:Authentication__LocalDevelopment__Enabled = "true"
aspire start --isolated --non-interactive
Remove-Item Env:\Authentication__LocalDevelopment__Enabled
```

Open the website endpoint shown by Aspire and use **Sign in as local contributor**
or **Sign in as local administrator** on the login page. No GitHub credentials are
needed. Browsing starts anonymously; existing logout returns to anonymous browsing.
Use **Choose local account** in the warning banner to switch accounts. Configured
external sign-in providers remain available.

The mode defaults off and refuses to start outside `Development`. Sign-in and
synthetic cookie authentication require a loopback connection and a loopback
hostname (`localhost`, `127.0.0.1`, or `[::1]`); LAN/tunnel access is unsupported.
Forms require antiforgery protection. Synthetic sessions use a worktree-specific
cookie/protection scope separate from normal-mode sessions. Restart without the
enable setting to turn the mode off; old local-mode cookies do not sign you in
when the mode is disabled. Cookies are not scoped by port, so instances launched
from the same worktree share a local-mode cookie scope.

The two reserved passwordless users (`local-development-contributor` and
`local-development-administrator`, with matching `@thediscdb.invalid` addresses)
are created in the configured database on first local sign-in and retained for
repeatable ownership tests. They are not real GitHub accounts.

**This is not a data sandbox.** Use only a development database, development
storage, and safe integration settings. Contributions/admin actions write real
data, and configured email notifications or import/publishing integrations can
still execute. This feature does not isolate SQL/blob storage, change Aspire's
port configuration, or test the actual GitHub OAuth flow.

### Six Labors license

Release builds require a valid Six Labors license. For local builds, set the
`SixLaborsLicenseFile` environment variable to the absolute path of your
`sixlabors.lic` file. License files are ignored by Git and must not be committed.

The **Build and deploy Blazor app** GitHub Actions workflow reads the
`SIXLABORS_LICENSE` secret from the `production` environment (or repository
secrets). Store the complete license file contents in that secret. The workflow
writes it to the runner's temporary directory, exposes its path to MSBuild, and
removes the file after publishing, including when a build or test fails.

### Release import behavior

Imports merge a media item's releases by slug. A contribution workspace may contain
only one release, so releases absent from an import are retained; deleting a release
requires the explicit release-deletion workflow. Disc, title, and track updates
within an imported release retain their existing reconciliation behavior.

ContributionBuddy can explicitly opt into a new-release-only import for an existing
parent. This scope also limits asset and database processing; parent metadata, groups,
latest release date, and complete search identifiers are maintained. Sibling search
documents receive field-only updates when inherited groups change. Existing-release
updates, online admin imports, full-folder imports, box sets, and database seeding
retain their existing behavior.

If releases were overwritten by an earlier import, deploy the corrected importer
and re-import the media item's complete directory from the data repository.
The site's media-item detail cache can retain the old result for up to 12 hours;
restart the web app after repair to refresh it immediately.

### Search index rebuilds

Full search rebuilds load 100 parent items at a time using untracked split queries,
including only mapped titles, and upload up to 1,000 documents per request. Incremental
imports retain their existing batch size. The admin rebuild endpoint still runs
synchronously and deletes/recreates the active index before uploading documents;
avoid concurrent rebuilds and check the returned success/error summary.

---

## Tech Stack

| Layer             | Technology             |
|-------------------|------------------------|
| Backend           | ASP.NET Aspire (.NET 10.0) |
| Frontend          | Blazor |
| IDE               | Visual Studio          |

---

## Performance Baseline Script

Use the script below to capture repeatable homepage and infinite-scroll latency metrics before and after changes:

```powershell
pwsh .\scripts\measure-homepage-performance.ps1 -BaseUrl https://localhost:7443
```

It writes a timestamped JSON result under `web\scripts\` and prints median/p95 timings for:

- `/`, `/movies`, `/series` document fetches
- GraphQL first-page fetch for movies and series
- GraphQL sequential paging (scroll simulation) for movies and series

To compare a new run against a prior baseline:

```powershell
pwsh .\scripts\measure-homepage-performance.ps1 -BaseUrl https://localhost:7443 -CompareTo .\scripts\homepage-perf-YYYYMMDD-HHMMSS.json
```

---

## License

This project is licensed under the MIT License. See the [LICENSE](LICENSE) file for details.

---

## Contributing

We welcome contributions! Feel free to:

- Fork the repository
- Submit pull requests
- Open issues for bugs or feature requests

Please follow our [contribution guidelines](CONTRIBUTING.md) if available.

---

## Contact

For questions, feedback, or partnership inquiries, reach out via [web@thediscdb.com](mailto:web@thediscdb.com).
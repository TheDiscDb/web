# TheDiscDB.com

Welcome to the official repository for [thediscdb.com](https://thediscdb.com) � a web-based cataloging tool designed to document the contents of physical movie discs (Blu-ray, UHD, and DVD). Built to complement [MakeMKV](https://makemkv.com), this site helps users identify and organize disc titles, chapters, and metadata.

---

## Local Development Setup

To run the site locally, you'll need the following tools installed:

### Prerequisites

- [Docker Desktop](https://www.docker.com/products/docker-desktop/) configured to run Linux containers
- A [.NET 11-compatible Visual Studio](https://visualstudio.microsoft.com/) with ASP.NET and container development workloads, or the .NET CLI and Aspire CLI
- [.NET SDK 11.0.100](https://dotnet.microsoft.com/en-us/download) or a newer patch in the same SDK feature band (see `global.json`)

All active projects require .NET 11. Shared libraries and published Core/MakeMkv
packages no longer target .NET 8, 9, or 10; consumers must upgrade to .NET 11.
OpticalDiscParsers retains its browser-specific build as `net11.0-browser`.
Use a matching upgraded sibling `tools` checkout when building the tools.

### NuGet package versions

The repository-root `Directory.Packages.props` is the authoritative Central Package
Management (CPM) version list for both this repository and the sibling `tools`
repository, including tools-only dependencies. Add or update `PackageVersion`
entries there; keep project `PackageReference` items versionless and retain their
asset metadata. Restore and validate affected projects in both repositories after
a shared version update. CPM does not enable transitive pinning or add dependencies.

Web builds are self-contained: an independent checkout, including GitHub Actions,
discovers this file automatically. Do not copy just `code` without the root props
file. No parent-directory manifest or tools checkout is required by web CI.
Existing build/deploy, NuGet pack, and scan CLI publish workflows use a full checkout;
their authentication and Six Labors license setup are unchanged.

For tools development, use sibling directories `web` and `tools`. The tools-root
`Directory.Packages.props` imports this file and fails restore/build with a checkout
instruction if it is missing. Update web first when coordinating cross-repository
version changes; do not duplicate the current version list in tools.

Legacy CollectionEditor and SummaryFileLanguageServer
retain their original targets and package versions. Conflicting legacy versions use
explicit `VersionOverride` metadata in those projects; CollectionEditor's MAUI
references also retain `$(MauiVersion)` as overrides so the workload supplies it at
the original evaluation point. Legacy-only fixed versions live in the central list.
This migration does not repair legacy framework/workload or sibling API incompatibilities.

To audit direct and transitive dependencies from the repository root, use the public
CI config explicitly (the local private feed may be unavailable):

```powershell
dotnet restore code\TheDiscDb.slnx --configfile nuget.ci.config -p:NuGetAudit=true -p:NuGetAuditMode=all
dotnet list code\TheDiscDb.slnx package --vulnerable --include-transitive --no-restore --configfile nuget.ci.config
dotnet list code\TheDiscDb.slnx package --outdated --highest-minor --no-restore --configfile nuget.ci.config
```

Feed failures such as `NU1900` mean the audit is incomplete, not that dependencies
are vulnerability-free. `NuGetAudit=false` is only a local restore workaround.
Prefer supported stable updates within the current major version, keep related
package families aligned, and assess breaking major upgrades separately. Keep the
client's `strawberryshake.tools` manifest aligned with the StrawberryShake packages.

The deployment workflow produces a framework-dependent website. Before running it,
configure the target Azure App Service for the .NET 11 runtime; installing the SDK
on the build runner does not update the App Service runtime.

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
data, and configured email notifications can still execute. This feature does
not isolate SQL/blob storage, change Aspire's
port configuration, or test the actual GitHub OAuth flow.

### Admin review workflow

Contribution review ages use the latest submission-for-review history event, not
draft creation; older contributions without that event show **Unknown**. Unread
message indicators use the shared admin inbox state. Opening contribution history
acknowledges displayed messages for all administrators.

Release and disc editors enable automatic slugs by default while preserving the
stored slug until the name changes. Disable automatic slugs to edit them manually;
re-enabling regenerates the slug. Naming suggestions are explicit **Apply**
actions and never silently remove movie or show names.
Saving either editor returns to the contribution details page after the changes
have been saved.

The edit-suggestion queue defaults to active items, oldest first. Username links
filter active suggestions by that user. `/admin/changes/conflicted` holds Disc ID
conflicts; mixed bundles appear in both queues. Detail navigation preserves the
user, status and queue filters. Use **Ctrl+Left/Right** for previous/next and
**Ctrl+Enter** to approve all pending changes. Shortcuts are disabled in editable
fields, open dialogs and while processing. Successful approval advances to the
next active suggestion, or returns to the filtered list; unresolved conflicts
remain on the detail page.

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

Release generation, database import, and data-repository publishing run through
ContributionBuddy or TaskBuddy, not the website. Admin contribution details retain
the copyable ContributionBuddy command, review/status actions, and history.
The online import workspace and retired import applications have been removed;
old workspace URLs use the normal not-found page. See the
[retirement and Azure cleanup runbook](docs/ONLINE-IMPORT-RETIREMENT.md) before
removing deployed import settings, mounts, or credentials.

The contribution Release Details screen requires title metadata from TMDB before
it enables the release form. Failed or empty lookups show a retry option and a
link back to title search, without discarding the saved disc scan. Retrying
restores the release draft after metadata loads successfully.

Imports merge a media item's releases by slug. A contribution workspace may contain
only one release, so releases absent from an import are retained; deleting a release
requires the explicit release-deletion workflow. Disc, title, and track updates
within an imported release retain their existing reconciliation behavior.

ContributionBuddy can explicitly opt into a new-release-only import for an existing
parent. This scope also limits asset and database processing; parent metadata, groups,
latest release date, and complete search identifiers are maintained. Sibling search
documents receive field-only updates when inherited groups change. Existing-release
updates, full-folder imports, box sets, and database seeding
retain their existing behavior.

If releases were overwritten by an earlier import, deploy the corrected importer
and re-import the media item's complete directory from the data repository.
The site's media-item detail cache can retain the old result for up to 12 hours;
restart the web app after repair to refresh it immediately.

### Chapter timestamps

Chapters optionally store `StartSeconds`, measured from the beginning of their title.
`null` (or an omitted JSON property) means unknown; `0` is a known start at the beginning.
Existing chapter JSON remains valid, and database rebuilds retain timestamps from disc JSON.

New disc contributions derive timestamps from the uploaded Optical Disc Manifest (ODM)
when chapter names are saved and when release files are published. Matching requires the
same disc content hash, unambiguous playlist/DVD title, runtime, segment map, and chapter
count. Starts retain the ODM's fractional seconds; DVD display runtimes are not used to
rescale them. Publication requires contiguous, 1-based chapter indices.

Missing ODMs leave timestamps unknown. Missing timings, mismatches, and invalid timelines
preserve the chapter names and log a server-side/admin warning instead of guessing timestamps. This
includes extra menu-only labels such as Criterion's trailing "Color bars"; no label is
automatically deleted. This change does not backfill existing releases or change exports.

### Search index rebuilds

Full search rebuilds load 100 parent items at a time using untracked split queries,
including only mapped titles, and upload up to 1,000 documents per request. Incremental
imports retain their existing batch size. The admin rebuild endpoint still runs
synchronously and deletes/recreates the active index before uploading documents;
avoid concurrent rebuilds and check the returned success/error summary.

### GraphQL disc loading

Release discs reference shared canonical discs. The public GraphQL schema retains
`format`, `contentHash`, and `titles` on release discs, but metadata-only selections
do not load titles, chapters, or tracks. Separate DataLoaders batch canonical disc
IDs and reuse results only within the current request.

Title details use untracked, identity-resolving split queries to avoid multiplying
chapter rows by track rows. Collection filters and sorting are applied to the
loaded graph independently for each selection, including aliases. There is no
cross-request disc cache; subsequent requests observe database updates.

The focused relational cases are in `ReleaseDiscProjectionTypeInterceptorTests`.
Run them and the existing GraphQL compatibility cases from the repository root:

```powershell
dotnet run --project code\TheDiscDb.UnitTests -- --treenode-filter "/*/TheDiscDb.UnitTests.GraphQL/*/*"
```

### Sitemap generation

Sitemaps stream untracked projections of URL fields instead of loading complete
media, release, disc, and title entities. Only mapped titles contribute title
URLs; shared canonical discs still produce URLs for each owning release.
Existing categories, URL formatting, priorities, and 50,000-URL pagination remain.

The 15-minute caches stay separate by host. Cache misses are serialized within
each application instance and rechecked before rebuilding, so concurrent index,
category, or groups requests do not launch duplicate database scans. Failed or
cancelled builds are not cached; cancelling a waiting request does not cancel
the active request's build. Index, category, and groups XML is written directly
to the response with an asynchronous XML writer, flushing the opening and
completed documents. Category and groups sitemaps also flush every 128 entries;
the small sitemap index does not need batch flushing. Group sitemaps cache URL nodes
rather than serialized XML. No full-document XML string or byte array is built.
Request cancellation stops serialization; slow clients apply backpressure at
each flush. A cold cache still requires URL generation to finish before XML
streaming begins; this is not database-to-client streaming.

---

## Search by disc

The desktop navigation's disc icon to the right of the search box opens
`/search/disc`, with a **Search by disc** tooltip.
Link directly to `/search/disc?dischash=<disc-content-hash>` to search a known
hash without selecting a folder. Omitting `dischash` keeps the folder-scanning
workflow. Hash-only searches show the same results; select the disc folder
before submitting the disc or adding a release.
Results hide the scanning instructions and folder picker. Use the results'
scan/search link to return to the folder-scanning workflow.
Insert a DVD, Blu-ray, or UHD disc and select its root folder (containing
`VIDEO_TS` or `BDMV`). The browser needs explicit folder permission; it cannot
automatically inspect the drive. Chrome and Edge support direct folder access,
with an alternative folder picker for restricted folders and other browsers.

The search calculates the existing disc content hash and links to matching movie,
series, and boxset releases, with front-cover thumbnails when available.
Searching is public and does not upload video or generate a full manifest.
When a folder scan matches a disc with missing identifiers, it automatically creates
a suggested edit containing only the missing Disc ID and/or Matrix256 fingerprint,
then automatically approves and applies it through the existing review flow.
Validation conflicts remain for manual review. Existing identifiers (including those
stored on a shared disc's sibling release) are preserved, and identical pending
suggestions are not submitted again.
Hash-only searches cannot backfill identifiers. Signed-in scans use the current user's
ID; anonymous scans use `EditSuggestions:AnonymousDiscSearchUserId`, which defaults to
`anonymous-disc-search`. This is a dedicated attribution ID, not a login account.
The public identifier endpoint is limited to ten requests per minute per IP.
**Submit this disc** prepares a
full browser-local scan only after a no-match result. **Add a new release** reuses
a matching movie/series disc; boxset-only matches use a full scan and movie/series
title selection. Login is required only when continuing into a contribution.
Keep the disc inserted and the page open until scan preparation finishes.
The navigation button is hidden below the desktop breakpoint.

---

## Tech Stack

| Layer             | Technology             |
|-------------------|------------------------|
| Backend           | ASP.NET Aspire (.NET 11.0) |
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
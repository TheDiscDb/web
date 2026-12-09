# Online import retirement and Azure cleanup

The website's `/admin/contribution/{id}/import` workspace has been removed.
Old URLs return the site's normal not-found response. The website no longer
generates release files, imports them into SQL, commits/pushes a data checkout,
or opens import PRs. ImportBuddy, DiscDataImporter, and GitImporter have also
been removed from the tools repository.

Use ContributionBuddy for generation, import, and publishing, or the configured
TaskBuddy auto-import worker. Admin contribution details retain the copyable
ContributionBuddy command, review/status actions, and history. Contributions,
imported data, notifications, and database seeding are unchanged.

**This is a manual operator runbook, not an automatic cleanup script. No live
Azure resources were inspected or changed for this removal.** Resource names
and ownership must be verified before running the commands below.

## 1. Inventory and protect recoverable work

The deployment workflow names App Service `thediscdb`. AppHost settings also
contain `discdbstatic` and `thediscdb` as existing-resource parameter values;
these are hints, not proof of the current production layout or exclusive use.
The source does not identify the online import's live file share or mount ID.

Select the correct subscription, resource group, app, deployment slots, and any
separate migration host. Record current import settings and mount mappings in
secure operator storage for rollback. Do not publish PATs, connection strings,
storage keys, or full app-setting/mount output.

These inventory commands expose names only:

```powershell
$subscriptionId = "<confirmed-subscription-id>"
$resourceGroup = "<confirmed-resource-group>"
$app = "<confirmed-app-name>"
az account set --subscription $subscriptionId
az webapp config appsettings list --resource-group $resourceGroup --name $app --query "[].name" --output tsv
az webapp config storage-account list --resource-group $resourceGroup --name $app --query "keys(@)" --output json
```

For each slot, repeat with `--slot "<slot-name>"`. Inspect the selected mount's
account, share, and mount path privately in the portal. Raw storage-account
configuration output can include access keys.

Identify every consumer of the share and credentials: other apps/slots,
ContributionBuddy, TaskBuddy, seeding, scheduled jobs, and deployment scripts.
Reconcile any in-progress import against contribution status, SQL, generated
files, pushed branches, and open PRs. Archive uncommitted/unpushed work before
discarding the cached checkout or workspace directories. Do not delete the data
repository or close/delete PRs and branches indiscriminately.

## 2. Deploy and migrate seeding configuration

Deploy the removal before removing infrastructure or credentials. Verify the
site, images, submission, review/history/status actions, and active tool imports.
Confirm the old import URL returns 404 rather than a login page or import form.

DatabaseMigration still needs a local data directory for seeding and canonical
disc reference resolution. Its `DataImporterOptions` binding changed from
`ContributionImport` to `DataImporter`:

| Old migration-host setting | Replacement |
|---|---|
| `ContributionImport__DataRepositoryPath` | `DataImporter__DataRepositoryPath` |
| `ContributionImport:DataRepositoryPath` | `DataImporter:DataRepositoryPath` |
| Other configured importer options under `ContributionImport` | Same option under `DataImporter` |

AppHost now forwards `DataImporter__DataRepositoryPath` to migrations
automatically. For separately configured migration hosts, move the intended
values before removing the old keys. Preserve `DatabaseMigration:DataDirectoryRoot`
(or `DatabaseMigration__DataDirectoryRoot`) and AppHost's `DataDirectoryRoot`.
Keep any file mount the migration host actually needs.

The website itself no longer needs a data-repository checkout, workspace mount,
or GitHub publishing credentials. This does not change the separate
ContributionBuddy/TaskBuddy configuration.

## 3. Detach the import-only mount

Only after confirming the mapping serves the retired website importer, detach
that mapping:

```powershell
az webapp config storage-account delete --resource-group $resourceGroup --name $app --custom-id "<confirmed-import-mount-id>" --output none
```

Repeat explicitly for affected slots using `--slot`. This removes the mount
configuration, **not** the underlying share. Configuration changes can restart
the app; perform them in an appropriate maintenance window.

Inspect custom startup commands or scripts for import-only mount, clone, fetch,
and Git credential setup. Remove only those steps; preserve other startup work.
Do not delete App Service's built-in content share or change
`WEBSITE_CONTENT*`/`WEBSITES_*` settings merely because they mention storage.

## 4. Remove retired settings and exclusive secrets

On the **website**, remove the configured variants of these retired settings:

- `ContributionImport:DataRepositoryPath`, `ContributionImport:WorkspacePath`,
  `ContributionImport:GitPullTimeoutSeconds`, and any remaining options in that
  feature section.
- Import publishing's `GitHub:Token`, `GitHub:RepoOwner`, `GitHub:RepoName`,
  `GitHub:DefaultBranch`, `GitHub:CommitAuthorName`, `GitHub:CommitAuthorEmail`.
- `UseAzureFileShare`, if present; the old AppHost flag was unused.

Environment/App Service settings may use double underscores instead of colons.
Review the name-only inventory first, then construct an explicit list of the
names actually present. For example, after checking ownership:

```powershell
$retiredSettingNames = @(
    "ContributionImport__DataRepositoryPath"
    "ContributionImport__WorkspacePath"
    "ContributionImport__GitPullTimeoutSeconds"
    "GitHub__Token"
    "GitHub__RepoOwner"
    "GitHub__RepoName"
    "GitHub__DefaultBranch"
    "GitHub__CommitAuthorName"
    "GitHub__CommitAuthorEmail"
    "UseAzureFileShare"
)
# Edit the list to match reviewed names, including colon variants if present.
az webapp config appsettings delete --resource-group $resourceGroup --name $app --setting-names $retiredSettingNames --output none
```

Review slot-specific/sticky settings separately and repeat with `--slot` where
appropriate. If old importer settings were supplied through an entire JSON
configuration value, edit only that section rather than deleting the whole value.

Remove matching obsolete entries from deployment variables, local user-secrets,
Key Vault/App Configuration references, and operator scripts. Migrate seeding
values first. For the deleted tools' local user-secrets, remove only secrets
confirmed exclusive to those applications; do not clear a shared secrets store.

Do not remove `Authentication:GitHub:*` or `Authentication__GitHub__*`: those are
sign-in settings, not the removed `GitHub` publishing section. Preserve the
deployment identity's secrets and any credentials still used by active tools.
Deleting a setting/reference does not revoke the underlying credential.

## 5. Reclaim only exclusive storage and credentials

After the deployed app is healthy without the mount:

1. If the share is exclusively a cached import checkout/workspace and recoverable
   work has been archived, delete **that specific share** through Storage account
   > File shares. Review snapshots, Azure Backup protection, soft-delete
   retention, and billing implications. Do not disable account-wide soft delete
   to force immediate erasure. If the share is shared, keep it; remove only
   explicitly reviewed retired workspace paths, not its root.
2. Keep the storage account unless every service/container/share and every
   consumer is confirmed exclusive to this feature. Never delete an entire
   resource group as an import-cleanup shortcut.
3. Revoke a publishing PAT or deploy key only if dedicated to the online importer.
   If shared with active tools, migrate those consumers to appropriate credentials
   before revocation. Likewise, remove only feature-exclusive secrets and
   narrowly scoped role assignments. Do not rotate shared storage account keys,
   delete a shared managed identity, or remove GitHub OAuth access.
4. Review any import-exclusive jobs, backup schedules, alerts, private endpoints,
   or DNS entries discovered during inventory. The source does not establish
   that any such resources exist; do not delete resources on speculation.

Azure Files soft delete applies to whole shares, not individual files, and
retention/billing depend on the configured policy and billing model. Record
remaining protected/soft-deleted storage and any continued charges rather than
assuming detachment or deletion immediately eliminates all costs.

## Preserve these resources and data

- Website/App Service plan, deployment identity, and CI/CD credentials.
- SQL database, contribution records/status/history, and imported release data.
- Images and contributions blob containers, ImageSharp cache storage, and the
  storage accounts used by them.
- Azure Search and active indexing infrastructure.
- Sign-in providers, Mailgun, and credentials/mounts used by active tools or
  database migration/seeding.

No database purge or schema migration is required for this retirement.

## 6. Verify and record the rollback boundary

Repeat the name-only inventory to confirm the retired settings/mount are absent.
Check the old URL's 404, website images, submission/editing, admin review/status/
history, notifications, active tool imports, and migration/seeding. Record actual
resource IDs and actions in private operator records.

Before share/credential deletion, rollback can restore the old release with its
preserved settings/mount. After deletion, rollback also requires restoring the
archived checkout/work and reissuing any revoked exclusive credential. Do not
deploy old importer code into an environment missing its prerequisites.

## References

- [App Service storage mount commands](https://learn.microsoft.com/en-us/cli/azure/webapp/config/storage-account)
- [App Service app settings commands](https://learn.microsoft.com/en-us/cli/azure/webapp/config/appsettings)
- [Azure Files soft delete](https://learn.microsoft.com/en-us/azure/storage/files/storage-files-prevent-file-share-deletion)

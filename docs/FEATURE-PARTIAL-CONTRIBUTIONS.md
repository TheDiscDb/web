# Partial Contributions

## Status

**Implementation in progress, 2026-12-23.** The data-contract changes are approved.
This document describes the implementation contract and published-site UI in the
working tree, not a production deployment or verification of file PR merges.

The published-site slice includes release/disc detail displays, reviewed
declare/update/clear forms, and the public `/partials` hub. Contribution drafts,
logs-only submission, saved-completion compatibility, migrations, import protection, and
file-publication tracking must be validated together before rollout.

The standalone **Add Missing Disc** contribution flow already exists for movie/TV
release edit pages. Reuse it rather than implementing a whole-disc edit suggestion.
Boxset missing-disc contributions remain deferred.

## Three independent kinds of work

User-facing copy uses **partial status**, **Mark as partial**, **Missing discs**,
**Partial identification**, and **Reason**, not "declaration" or "declare".
Internal type names and existing URL/filter values remain unchanged.

| Work needed | Source | Display |
|---|---|---|
| Missing discs | Explicit release declaration | **Missing discs** |
| Partial identification | Explicit canonical-disc declaration | **Partial identification** |
| No published identified items | Derived from `Title.HasItem` / `Title.Item` | **Zero identified items** |

Scan-title count is not identified-item count. A disc with many scanned titles but
no published `Item` still has zero identified items. Conversely, one identified
title removes that derived signal without proving complete identification.
Do not assume every Engram submission is empty; inspect published identification.
Private intake placeholders and unreviewed contributions never enter the hub.

Absence of a declaration means **undeclared**, not verified complete.
A release declaration says discs are missing from the release; it says nothing
about the completeness of identification on discs already present.

## Approved public contract

Optional `partial` objects live in movie/TV `release.json` and canonical
`disc*.json`. No expected disc counts, placeholder disc slots, `.ref` changes, or
`boxset.json` marker contract are introduced.

```json
{
  "partial": {
    "reason": "MissingDisc",
    "note": "The UHD disc is still missing; the Blu-ray is documented."
  }
}
```

```json
{
  "partial": {
    "reason": "OnlyIdentifyingMainFeature",
    "note": "The interviews still need identification."
  }
}
```

Release reasons:

- `OnlyOwnThisFormat`
- `MissingDisc`
- `DiscDamagedOrUnreadable`
- `Other`

Canonical-disc reasons:

- `OnlyIdentifyingMainFeature`
- `ExtrasOutOfScope`
- `LogsOnlyForOthersToComplete` (legacy compatibility only; not offered in reason choices)
- `Other`

Reasons are strict string enums. Public notes are plain text, trimmed, and limited
to 1,000 characters. Every partial declaration requires a nonblank note for every
reason, for both releases and discs. Saving drafts, submitting suggestions, and
reading or writing partial declarations all enforce this requirement.
The forms instruct contributors to provide as much detail as possible about what
is missing. The serialized declaration requires both `reason` and `note`.
Malformed declarations fail validation rather than silently
disappearing. Existing files without `partial`, or with `partial: null`, remain
readable. Writers omit absent declarations; an approved clear removes the whole
`partial` property.

The domain exposes `Release.Partial` and `Disc.Partial` as typed nullable records.
EF maps reason/note onto the owning release/canonical disc; computed `IsPartial`
is not persisted or exported. There are no marker columns on `ReleaseDisc` and no
persisted zero-identification flag.

Canonical identification is shared through disc references, including boxsets.
Declaring, updating, or clearing it affects **every release using that disc**.
The public detail pages, declaration form, and user/admin suggestion review pages
explain this scope.

## Declaration and clearing workflow

Signed-in users use the release edit page for missing-disc declarations and the
disc edit page for identification declarations. Each form supports:

- **Keep**: leave the current declaration untouched; no submission.
- **Set**: declare a gap or change its reason/public note.
- **Clear**: explicitly request removal of an existing declaration.

These are normal reviewed edit suggestions:

- `release.partial.update`
- `disc.partial.update`

On published edit pages, partial status is submitted separately from metadata.
A successful submission shows an inline confirmation and a link to the suggestion,
without navigating away or discarding unsaved metadata. Existing partial status
uses the site's framed edit button to change its reason or note; removing published
partial status remains administrator-only.

Contributor and administrator suggestion review pages show a readable
current/proposed table for partial status, reason, and note instead of the raw
JSON diff. Keep retains the captured status; Clear displays an unmarked proposed
status. Notes remain escaped plain text with preserved line breaks.

The original declaration is captured **when the form loads**, not at submission
or approval. Proposed details carry the explicit action because null in ordinary
scalar suggestions means “no change,” not “clear.” The original snapshot uses
`Keep` plus the original declaration; a clear proposal carries no declaration.

Targets use media/boxset slug, release slug, and disc slug/index, with available
format/content hash guards. Never persist rebuildable integer entity IDs in
suggestions. Existing trusted-user, review, conflict, history, and notification
rules remain applicable.

**Neither adding a disc nor identifying a title automatically clears a
declaration.** Clearing requires an explicit reviewed decision against the
captured snapshot. A stale clear must not erase a newer reason or note.

Partial review reloads tracked state and commits baseline validation, application,
and Applied status in one serializable transaction inside EF's execution strategy.
Conflict resolution can refresh the status baseline, never the proposed canonical
format/content-hash identity: replacing a canonical disc still blocks application.

On the disc identification page, an inline **Mark this disc as partial**
checkbox sits below the filters. The release contribution summary has the same
**Mark this release as partial** control below the Add Disc row and above the disc list, with
missing-disc reasons rather than identification reasons. It is available for
editable, standalone movie/TV release drafts, not existing-release additions,
disc-completion requests, or boxsets. The release edit page no longer links to the
separate declaration page.

The release's disc list shows a **Partial** column instead of log-upload status:
**Yes** when the disc has an active draft partial declaration, otherwise **No**.
Retained reasons on unmarked drafts do not count as active declarations. Copied-disc provenance
remains below the disc name.

Both controls reuse the site's `HelpPopover` question-mark component for matching
hover, keyboard focus, click-to-pin, and dismissal behavior.
Checking it opens a dialog for the reason and required public note, with guidance
to explain what is missing in as much detail as possible. **OK** saves immediately
and closes the dialog on success; **Cancel**,
Escape, or closing the dialog leaves the saved status unchanged. An edit icon
reopens the dialog for an already-partial disc. **Done Identifying** is disabled
while the dialog is open or a status save is running, and permits continuing with
no identified titles only after the partial status has been saved.
While a contribution remains editable, unchecking either control immediately removes the draft's
proposed declaration without review. Failed saves leave the saved checkbox state
unchanged and show an error for retry. Release and disc drafts expose a persisted
`IsPartial` boolean. Unchecking sets it to false and retains the existing
`PartialReason` and `PartialNote`, so rechecking prefills the dialog even after a
refresh or returning later. There are no separate remembered-value fields.
Retained details on an unmarked draft never produce a public `partial` export
or bypass submission validation. Draft `PartialAction` values are Keep/Set;
database constraints keep the boolean and action consistent. Removing a
published partial status uses a reviewed suggested edit, not a contribution draft.
The declaration editor also offers **Not marked partial**
for pending release/disc flags. Neither action clears an existing published declaration.
Both save paths run their entire serializable transaction inside the configured
EF execution strategy and reload tracked state before each retry.

The submission checklist rechecks saved items for every disc and names failing
discs on release and boxset reviews. A new standalone release disc marked partial
may have no identified titles when scan/log evidence is present. Unmarked discs
and boxset members must have at least one identified item. Copied discs are checked
against the identified items on their published source disc; a draft partial flag
or uploaded logs/manifests cannot bypass that source check.

The bulk partial-status page saves only changed release/disc inputs, checks those
inputs against their loaded baselines, and rejects stale edits to the same status.
Independent changes from another editor are preserved; structural disc changes
require reloading. Legacy logs-only reasons remain readable, but editing one
requires choosing a supported replacement. Contributor dialogs do not overwrite
unsaved administrator inputs or share their validation errors.
The migration preserves active status and copies any previously remembered
reason/note into the existing draft fields before dropping the remembered columns.

Admin contribution release and disc edit forms also offer partial status, reason,
and public note fields, saved through their existing Save buttons. They use the
same validation and retained draft reasons. Missing-disc additions,
completion requests, and boxsets do not gain release declarations; copied discs
remain read-only for partial status. Explicit disc clearing is available only for
completion requests. Review summaries omit unchanged declarations instead of
displaying a "Keep the current declaration" message.

## Published-site discovery and completion

The contribution identification page keeps reused discs read-only within a release
draft and provides per-title edit links to the shared published disc instead. It
does not show draft-editing instructions or generated filenames for that view.
Completion drafts without retained scan/log evidence show an upload action rather
than describing the disc as a copied release disc.

`/partials` is a public server-rendered, paginated hub linked from `/contribute`
and disc search results, not the shared site layout or gap displays. GET filters offer All
(the default) and distinguish:

1. Missing discs.
2. Declared partial identification.
3. Zero identified items.

Media-type and reason filters narrow results independently. All combines matching
release and disc work without duplicating releases. A reason in All matches only
the corresponding explicit partial statuses, not unrelated zero-identified discs.
The hub
queries only published releases/canonical discs and shows 25 releases per page with numbered navigation and a
page count. Paging preserves filters and clamps out-of-range requests to the last
page. Cards show the release front cover and only links to the existing release,
matching discs, and their relevant Add Disc or Identify titles actions.
Identify titles includes `showAllTitles=true` so the disc's title table initially
shows unidentified source files as well as identified items. Each unidentified
source file has an icon-only edit link to the existing title suggested-edit form.
The Show all titles switch remains user-toggleable; ordinary disc links retain
the identified-only default.

The All query combines separate missing-disc, partial-identification, and
zero-identification branches with `UNION`, preserving unique releases without a
combined nested-existence `OR` predicate. The exact count remains a separate query.
The bounded page projects only card fields and disc summaries in one statement;
SQL computes the zero-identification flags with existence checks rather than
materializing canonical titles or identified-item graphs. Release ordering remains
parent title, release slug, then release ID. No cached status flags, new indexes,
configuration settings, or database migrations are required for this optimization.

Published release and disc edit pages show a compact read-only partial-status
summary to contributors. Release and disc edit pages also offer a **Mark this
release/disc as partial** checkbox and a reason/note dialog that submits a reviewed
suggested edit. An already-partial item has a checked checkbox and an edit icon for
suggesting a new reason; cancelling the dialog changes nothing. Disc suggestions
use identification reasons and target the canonical disc shared by its releases,
without changing release partial status. Removing published partial status
remains admin-only. These admin actions remain inside the collapsed **Manage partial
status** control using the Admin policy, with administrator checks in the submit
handler. Contributors can still mark their
own editable contribution drafts as partial. Adding a disc or identifying a
title does not automatically clear published partial status.

Release and disc pages use yellow text-labelled badges. Reasons and escaped public
notes are visible without hover on their detail pages. Release tiles and disc
lists show only small Partial badges, independently for the release and canonical
disc, without reasons or notes. Disc lists retain a compact zero-identified-items
indicator when no explicit disc partial status exists. When the reason is Other, the status summary
shows the public note without the redundant Other label. Boxset detail/disc pages display their shared
canonical-disc state without advertising unsupported missing-disc additions.

### Missing discs

**Add a missing disc** links to the existing movie/TV release edit page's
`#add-missing-disc` flow. It creates an owned, resumable contribution, checks
duplicates, and appends one disc using the next available index. It does not
renumber existing discs or rewrite their slugs, references, or URLs.

### Identification

The disc page links individual unidentified published source files directly into
the existing `DiscItemEdit` snapshot-diff workflow. Incremental edits preserve
existing identification. When no unidentified source files are available, the UI
explains that existing identification can be reviewed or more scan evidence is
needed.

Identification uses the existing suggested-edit forms, not a separate contribution
creation workflow. The unshipped completion-start and completion-review routes,
services, and completion-only database model have been removed. The cleanup
migration removes experimental completion drafts and their contribution history;
regular contributions and existing suggested edits are preserved.
Partial status changes still use reviewed suggestions; identifying a title or
adding a disc never automatically clears the status.

## Publication and rollout requirements

Approved marker changes apply to the database through the existing change
framework and require affected public caches to be invalidated. Their natural-key
payloads enter the existing applied-but-unsynced file-publication rail.

Outstanding partial transitions protect only related Add Disc targets (the same
release or a shared canonical disc); other unsynced edit types retain the global
publication guard. Canonical matching and pending-transition replay consistently
trim and ignore case in format/hash values. Non-dry-run LocalPath sync runs from
a fresh temporary clone of default, preserving operator edits while observing
merged transitions. Dry-run retains its configured-workspace behavior.

**Opening a data-repo PR is not durable incorporation into the data repo.**
Track publication correlation and actual merge/application state. Failed, open, or
closed-without-merge PRs must remain recoverable, and reimport/rebuild must not
silently overwrite outstanding approved decisions. Canonical disc changes write
the canonical JSON, not each referencing `.ref`.

Deploy compatible readers, migrations, validation, and change handlers before
enabling writers. Do not backfill declarations from historical origin or scan
counts. Do not rewrite all older files merely to insert null markers. Removing
UI/writers must not delete existing public declarations.

Focused UI coverage checks derived identification, category/reason filtering,
SQL translation, canonical boxset visibility, supported CTA targets, natural
disc slug/index routing, and safe public-note rendering. End-to-end rollout also
requires declaration/file round trips, approval/stale-clear checks, reimport and
PR lifecycle recovery, logs-only validation, and seeded-completion preservation.
No live-production mutation is needed for these checks.

## Deferred work

- Revisit contribution editability across release and disc pages, especially
  `ReadyForReview` contributions. The release partial checkbox is hidden after
  submission, but the disc page and other editing controls are inconsistent.
  Audit partial-status changes, adding/editing/deleting/reordering discs,
  identification, uploads, and submission actions; consistently disable or hide
  unavailable actions and enforce the same restrictions in server save paths.
  This is a follow-up, not a behavior change in the current implementation.
- Boxset missing-disc contributions.
- Completion notifications, analytics, and hub prioritization.
- Separate metadata/asset completeness categories.
- Additional reason codes justified by actual usage.

# Optical Disc Manifest reconciliation

The canonical contract is maintained in
[TheDiscDb/optical-disc-manifest](https://github.com/TheDiscDb/optical-disc-manifest).
The implementation pin, schema digest and source path are recorded in
`code/TheDiscDb.OpticalDiscManifest/Schema/source.json`. This document records
the agreed reconciliation, not a second specification.

## Resolved contract differences

| Area | Agreed contract |
|---|---|
| `stream.sampleRate` | Positive integer Hz, not a display string. |
| `stream.language` | Lowercase three-letter code. Map DVD two-letter codes deterministically; preserve valid Blu-ray three-letter declarations. |
| `extensions` | Not allowed at any level. Diagnostics and unsupported-parser evidence stay in generation results/developer reports. |
| `title.source.part` | Core field: zero-based split-playlist part, requiring its original path. |
| `segment.cell` | Core field: one-based DVD PGC cell number. |
| `segment.dependentClip` | Core field: five-digit Blu-ray MVC dependent clip ID. |
| `file.modifiedAt` | Removed from the contract. |
| `title.label` | Optional descriptive label, 1-255 characters; not an identity key. |
| `title.displaySize` | Optional, maximum 64 characters; `sizeBytes` remains authoritative. |
| Identifier values/counts | Per-kind casing/length; exactly one content hash and at most one of each other kind. |
| `disc.files` | May be absent if never observed; nonempty/complete when supplied. Filesystem scanners must include it. |

Both generator and upload intake use the shared validator and its embedded schema.
Conformance also checks duplicate JSON keys, resource limits, NFC paths, duplicate
inventory paths, chapter counts and recomputed content hash/matrix256 when files
exist. An absent inventory means asserted identifiers, not a successful verification.
Stream declarations retain first-observed declaration order rather than sorting PIDs.
Title size is omitted when a required backing clip size is missing, never a partial
total presented as complete. Blu-ray whole-file measurements are not trimmed rip sizes.

## Checking and updating the pin

From the web checkout, with a clean committed canonical checkout:

```powershell
pwsh -File scripts\Sync-OdmSchema.ps1 -SpecRepository ..\optical-disc-manifest
pwsh -File scripts\Sync-OdmSchema.ps1 -SpecRepository ..\optical-disc-manifest -Refresh
dotnet run --project code\TheDiscDb.OpticalDiscParsers.Tests -p:NuGetAudit=false -- --progress off
```

`-Refresh` is an explicit reviewed update. It copies the canonical schema and
positive/negative/example fixtures and records their source revision. The check
fails on byte differences, stale fixtures or changed provenance. CI checks the
recorded canonical commit, never a mutable runtime download. To discover upstream
changes, compare an updated canonical checkout without `-Refresh` first.
The source spec commit must be available remotely before dependent CI can fetch it.

## Historical drafts and deployment

Existing data remains untouched. Historical manifests can contain string sample
rates, two-letter languages and extension evidence; they are not final-contract
documents. Internal stored-draft reading is explicit and must never be used as an
upload-validation fallback. New uploads require final-contract documents and
receive an actionable rejection when obsolete draft fields/types are present.
Data migration is a separate task, not part of schema synchronization.

Deploy aligned producer/intake code together. An already-loaded old browser client
may still generate an obsolete draft and must refresh/rescan after rejection.
Diagnostics are no longer recoverable from a final ODM alone; absence of a
diagnostic sidecar is not evidence that the scan had no warnings.
Browser uploads and saved scan drafts reject generation errors even when the
remaining JSON conforms; structural validity is not proof of a successful scan.
Public filesystem scans fail on incomplete inventories before format detection,
preserving the underlying access/I/O error rather than reporting "no disc".

The public scanner is `tools/tools/OdmScanner`; `OdmScanner.Dev` is the separate
research harness. Their shared filesystem adapter is the `TheDiscDb.DiscScan`
library in tools; the old web CLI project has been removed. The browser uses the
shared ODM generator directly, not this adapter. Release scripts and six-platform
package checks live in the tools repository. Stable spec/scanner publication remains
gated on platform evidence and explicit approval.

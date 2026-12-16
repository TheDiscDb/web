# Optical Disc Manifest spec drift

This document records where TheDiscDb's producer, its bundled schema and the published
ODM v1 specification
([`TheDiscDb/optical-disc-manifest`](https://github.com/TheDiscDb/optical-disc-manifest),
`schemas/v1/optical-disc-manifest.schema.json` and `specification/v1/README.md`) disagree.

## Overview

Compared against spec commit `a647c7e` ("Optical Disc Manifest v1 (draft)") and the
bundled `code/TheDiscDb.OpticalDiscManifest/Schema/optical-disc-manifest-v1.schema.json`
on 2026-12-16.

The two schemas share the same `$id`. The bundled copy therefore presents itself as the
published v1 schema, but [its README](../code/TheDiscDb.OpticalDiscManifest/Schema/README.md)
calls it a pinned copy while the two have diverged. Because the bundled schema is what the
generator tests and the upload path enforce, a manifest can pass TheDiscDb validation and
still fail a spec-conformant validator, or the reverse.

## Differences

"Committed data" counts `disc*.odm.json` files in the `data` repository on 2026-12-16.

### Producer output that the spec rejects

| Field | Spec | TheDiscDb | Committed data | Resolution options |
|---|---|---|---|---|
| `stream.sampleRate` | Integer Hz, `minimum: 1` (e.g. `48000`) | String, 1–50 characters. The generator writes `"48 kHz"`, `"96 kHz"` or `"192 kHz"` (`ManifestStreamMapper.MapSampleRate`); the model property is `string?` | 906 of 1,155 manifests (every manifest with an audio stream) | Emit integer Hz and change the model to `int?`, then regenerate or rewrite the committed manifests. Or change the spec to a string, but integer Hz is the better machine value. |
| `stream.language` | `^[a-z]{3}$` (ISO 639-2) | `^[A-Za-z]{2,3}(?:-[A-Za-z0-9]{2,8})*$`. DVD manifests write the IFO's two-letter ISO 639-1 code as-is (`DvdManifestBuilder` via `NormalizeLanguage`) | 60 of 60 sampled DVD manifests use two-letter codes | Map DVD ISO 639-1 codes to ISO 639-2 in the DVD builder (Blu-ray already writes three letters), then tighten the pattern. |

### Extensions the spec does not define

The spec's objects set `additionalProperties: false`, so a spec validator rejects manifests
that use any of these.

| Field | TheDiscDb use | Resolution options |
|---|---|---|
| `extensions` (root, `disc`, `title`, `stream`) and `$defs/extensions` | The generator writes scanner diagnostics under `thediscdb.optical-disc-manifest/scan-diagnostics` | Add the namespaced `extensions` object to the spec. |
| `titleSource.part` | Zero-based part of a Blu-ray playlist split at a non-seamless connection (`BluRayTitleMapper`) | Add to the spec, or move into an extension. |
| `segment.cell` | DVD cell number (`DvdManifestBuilder`) | Add to the spec, or move into an extension. |
| `segment.dependentClip` | Blu-ray 3D dependent-view clip (`BluRayTitleMapper`) | Add to the spec, or move into an extension. |
| `file.modifiedAt` | Allowed by the bundled schema, but the generator never writes it | Remove from the bundled schema, or add to the spec if it is wanted. |

### Validation that the bundled schema relaxes

These don't make generated manifests invalid, but the upload path accepts input the spec rejects.

| Rule | Spec | Bundled schema |
|---|---|---|
| Identifier values | A per-kind pattern: content hash and DVD Disc ID `^[0-9A-F]{32}$`, AACS Disc ID `^[0-9A-F]{40}$`, matrix256 `^[0-9a-f]{64}$` | One pattern for every kind: `^[0-9A-Fa-f]{32,128}$` |
| Identifier counts | Exactly one `thediscdb-content-hash`; at most one each of `matrix256`, `aacs-disc-id` and `dvd-disc-id` | At least one `thediscdb-content-hash`, with no maximums |
| `disc.files` | `minItems: 1` when present | No minimum |

### Spec fields the bundled schema lacks

| Field | Spec | Effect |
|---|---|---|
| `title.label` | Optional menu-facing name (e.g. a BD-J title label), 1–255 characters | The upload path rejects a spec-valid manifest that includes it. |
| `title.displaySize` | `maxLength: 64` | The bundled schema allows only 50 characters. |

## Checking for drift

Compare the two schema files structurally after any change to either. For example, fetch the
published schema with
`gh api -H "Accept: application/vnd.github.raw" repos/TheDiscDb/optical-disc-manifest/contents/schemas/v1/optical-disc-manifest.schema.json`
and diff it against the bundled copy, key by key. Update this document when a difference is
resolved or a new one is introduced.

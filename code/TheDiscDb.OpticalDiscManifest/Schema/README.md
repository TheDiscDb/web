# Pinned Optical Disc Manifest contract

`optical-disc-manifest-v1.schema.json` is the canonical schema pinned by the
repository/revision/path/SHA-256 in `source.json`. `Conformance` contains the
corresponding canonical examples and positive/negative fixtures.

This is the only canonical schema copy in web. The shared validator embeds it;
Contributions calls that validator rather than maintaining an independent schema
or structural-only upload implementation. Tools consume the same shared library.
No validation path downloads schemas or follows a producer-provided URI.

Run `scripts/Sync-OdmSchema.ps1 -SpecRepository <canonical-checkout>` to check
the pin, or add `-Refresh` after reviewing and committing canonical changes.
The script requires a clean source revision and checks schema/fixture bytes.
Runtime validation does not require the canonical checkout.

See [ODM reconciliation](../../../../docs/ODM-SPEC-DRIFT.md) for individual field
decisions and the historical-draft compatibility policy. The canonical v1
contract remains draft until the coordinated stable-release gate is satisfied.

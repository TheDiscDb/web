# Shared local-disc filesystem adapter

This project now builds the `TheDiscDb.DiscScan` library, not the retired
`thediscdb-scan` executable. Its directory/project name is retained for existing
solution references. The public scanner is **OdmScanner** in TheDiscDb/tools;
its release scripts also live in that repository.

`LocalDiscSource.TryOpen` accepts mounted disc roots, copied roots, and their
VIDEO_TS/BDMV directories. Public scanning and developer captures use
`requireCompleteInventory: true` and reject any returned warnings. Enumeration
includes system/hidden regular files, excludes reparse points/devices, and
does not silently omit inaccessible subtrees in complete-inventory mode.

The legacy default best-effort mode remains available to discovery callers; a
discovered candidate is not a successful complete inventory or verified manifest.
Control-file reads enforce the configured limit and reject changed/truncated sizes.
Payload files are represented by path and size only.

Filesystem/command tests moved with the public scanner to
`tools/tools/OdmScanner.Cli.Tests`. Shared generation/conformance tests remain in
`TheDiscDb.OpticalDiscParsers.Tests` in this repository.

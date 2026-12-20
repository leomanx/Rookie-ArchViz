# ADR 0002 — Portable image-only project v1

Status: implemented for Gate 0. Product version 1.1 is distinct from **project schema version 1**.

```text
project/
  manifest.json
  source/input.png               # or input.jpg, copied once
  outputs/<job-uuid>.png          # or .jpg, never overwrite an earlier output
  audit.jsonl
  project.lock                   # OS-exclusive writer handle while a job runs
```

Manifest records project ID/name/timestamps, source relative path/SHA-256/dimensions/sRGB declaration, source application/build, document fingerprint, view unique ID, projection and available camera vectors. Revit camera vectors retain feet; image imports declare unknown camera units. FOV, crop/phase/design-option/visibility/link reconstruction and geometry are not represented; the captured pixels are the image-only source of truth. sRGB is assumed for Gate 0; ICC conversion is not implemented.

Each job records ID, input hash, mock engine/model version, capability snapshot from worker, created UTC, state, error code, optional output metadata and retry parent. No seed is advertised. Identity output is byte-identical, labelled mock, and has no geometrical or AI claim. Source and prior outputs are hash-verified on every load/save. Immutability means application behavior and tamper detection, not an OS write-protection guarantee.

`schemas/project.schema.json` describes the current JSON. Runtime validation additionally checks containment, reparse points, image limits, hashes, unique job IDs, output naming and identity equality. Relative paths use forward slashes; absolute, parent traversal, ADS, Windows device names (including case-insensitive names with extensions) and linked paths are rejected. Files are limited to 64 MiB, 16,384 pixels/side and 40 MP; manifests to 2 MiB on load. Core inspects headers; Desktop uses WPF full decoding. No archive extraction is implemented.

Migration: synthetic legacy image-only **v0** has the same contract but omits source colorSpace; loading upgrades in memory to v1/sRGB. Only a later successful save persists v1. This is a tested migration seam, not a claim to support another released product format. Future versions are rejected.

Writes validate first and replace manifest via a sibling temporary file. A project writer lock prevents two app job sessions from overwriting each other's history; readers may open the previous atomic snapshot. The queue serializes requests per JobRunner; it is not a durable background scheduler. If Studio crashes, a prior queued/running job is marked INTERRUPTED when the next job is explicitly started; no automatic retry. A short-lived orphan mock worker may finish its partial file; partial/orphan files are never referenced as completed output. Automatic orphan cleanup and filesystem power-loss durability are deferred.

No SQLite needed for the small Gate 0 manifest history; a future index must remain rebuildable from portable manifests. No API keys, provider URLs or scripts are accepted in this schema. Unknown JSON fields are rejected. Audit is supplementary and may lag a manifest after an I/O failure; it is not a transactional database.

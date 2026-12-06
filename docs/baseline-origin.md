# Baseline origin and verification

- Source: https://github.com/chung6a8m/serenity-api, source branch `main` pinned at `288a1c714e9f9d206705ef6227654c017e6a33fd`, selected 2026-12-06.
- Destination: https://github.com/chung6a8m/serenity-api-multi-tenant-shared-database.
- Import runner evidence: https://github.com/chung6a8m/serenity-api-multi-tenant-shared-database/actions/runs/47619173690 — SUCCESS for copying snapshot to review branch (not build or SQL test).
- Blob integrity: **412/412 source tracked blobs have identical Git SHA** in destination review branch after adding upstream workflow; two destination-only files at comparison were provenance and one-shot importer.
- Original source CI workflow `.github/workflows/bootstrap.yml` restored via GitHub connector because the Actions token could not push a newly created workflow.
- License notices in `src/SerenityApi.Web/Upstream/` and all source files preserved by the import.
- New work follows [multi-tenant ADR](tenancy/ADR-001-shared-database.md), [roadmap](tenancy/roadmap.md) and [acceptance](tenancy/acceptance.md).
- Evidence classification: **SOURCE_IMPORTED**. Build, two-tenant SQL integration, new runtime isolation, security proof and target repo's full CI are **NOT_VERIFIED** at this point.

Historical `docs/evidence/SAPI-*` are copied source evidence. They must not be relabeled as destination results.

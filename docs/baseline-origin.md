# Baseline origin and verification

- Source: https://github.com/chung6a8m/serenity-api, source branch `main` pinned at `288a1c714e9f9d206705ef6227654c017e6a33fd`, selected 2026-12-06.
- Destination: https://github.com/chung6a8m/serenity-api-multi-tenant-shared-database.
- Import runner evidence: https://github.com/chung6a8m/serenity-api-multi-tenant-shared-database/actions/runs/47619173690 — SUCCESS for copying snapshot to review branch (not build or SQL test).
- Blob integrity: **412/412 source tracked blobs have identical Git SHA** in destination review branch after adding upstream workflow; two destination-only files at comparison were provenance and one-shot importer.
- Original source CI workflow `.github/workflows/bootstrap.yml` restored via GitHub connector because the Actions token could not push a newly created workflow.
- License notices in `src/SerenityApi.Web/Upstream/` and all source files preserved by the import.
- New work follows [multi-tenant ADR](tenancy/ADR-001-shared-database.md), [roadmap](tenancy/roadmap.md) and [acceptance](tenancy/acceptance.md).
- Independent SHA comparison at PR HEAD [`726d0728`](https://github.com/chung6a8m/serenity-api-multi-tenant-shared-database/commit/726d0728b92817f6345abc0fc88b21e80e9550c6): **410/412 source blobs unchanged**; only modified source files `README.md` and `AGENTS.md`, plus six destination-only tenancy/provenance docs.
- Target baseline CI at that SHA: [Bootstrap and authentication proofs #47619418344](https://github.com/chung6a8m/serenity-api-multi-tenant-shared-database/actions/runs/47619418344) **SUCCESS**: build, OpenAPI/SDK; TypeScript SDK 30/30, .NET SDK 35/35, SQL integration 308/309 (one explicitly skipped offline restore test). Source import runner is separate and not proof of build.
- Evidence classification: **SOURCE_IMPORTED + CI_VERIFIED for single-tenant baseline regression at `726d0728` only**. This correction produces a newer PR HEAD whose CI must be checked separately. Two-tenant runtime isolation, migration/restore rehearsals and production readiness are **NOT_VERIFIED**.

Historical `docs/evidence/SAPI-*` are copied source evidence. They must not be relabeled as destination results.

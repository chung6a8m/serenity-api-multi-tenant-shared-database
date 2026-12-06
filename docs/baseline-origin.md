# Baseline origin and provenance

- Source repository: https://github.com/chung6a8m/serenity-api
- Source branch at selection: `main`
- Source HEAD pinned on 2026-12-06: `288a1c714e9f9d206705ef6227654c017e6a33fd`
- Destination: https://github.com/chung6a8m/serenity-api-multi-tenant-shared-database
- Intended database model: one SQL Server shared database, tenant-owned rows isolated by a mandatory `TenantId`, with explicit treatment of global tables.
- Provenance policy: preserve applicable upstream Serenity/Serene notices and trace the original source; changes in this repository do not modify the source repository.
- Verification: no build, SQL integration or cross-tenant isolation tests have been executed for this destination as of this initialization commit. Any later transplant or implementation must record its own source HEAD and results.

This file establishes provenance, not runtime multi-tenant acceptance.

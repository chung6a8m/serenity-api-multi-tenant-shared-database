# MTSD-06 — Kiểm chứng CI sau merge PR #12

Ngày 2026-12-06 theo Asia/Bangkok. Workflow **Bootstrap and authentication proofs** chạy theo sự kiện `push` lên `main` tại commit `8dd7f013024399a8efa7045fe292159bb64bed4d` và kết thúc **SUCCESS**. Job `bootstrap` chạy trên Ubuntu 24.04 x64, .NET SDK 10.0.404, Node 26.13.1 và SQL Server 2022 Developer `16.0.4305.5`. [GitHub Actions run #47642726154](https://github.com/chung6a8m/serenity-api-multi-tenant-shared-database/actions/runs/47642726154).

Đối chiếu SHA, sự kiện và kết quả bằng `gh run view 47642726154 --json conclusion,event,headSha,jobs,url`. Số liệu lấy từ artifact `sapi-bootstrap` và log bước `Verify host OpenAPI and generated SDKs`. [Job log](https://github.com/chung6a8m/serenity-api-multi-tenant-shared-database/actions/runs/47642726154/job/146060547366) · [Artifact sapi-bootstrap](https://github.com/chung6a8m/serenity-api-multi-tenant-shared-database/actions/runs/47642726154/artifacts/15984494389).

| Phạm vi | Kết quả | Evidence |
| --- | --- | --- |
| SQL/TestServer integration | 337 tổng, 333 PASS, 0 FAIL, 4 explicit skipped | `CI_VERIFIED` cho các ca đã chạy. `tests.txt`. |
| .NET SDK | 35/35 PASS | `CI_VERIFIED`. `dotnet-sdk-tests.txt`. |
| TypeScript SDK | 32/32 PASS | `CI_VERIFIED`. `typescript-sdk-tests.txt`. |
| Web probe | 4/4 PASS | `CI_VERIFIED`. `web-probe-tests.txt`. |
| Contract tooling | 6/6 PASS | `CI_VERIFIED`. Log của `node --test scripts/api-contract.test.mjs`. |

Bốn ca restore dưới đây có trạng thái `EXPLICIT_NOT_RUN_IN_CI`, do cấu hình chạy explicit của xUnit trong job này.

- `WarehouseTenantPreparationTests.PreUpgradeBackupRestoresLegacySchemaAndWarehouseChecksum`
- `WarehouseTenantPreparationTests.PreCutoverBackupRestoresTenantAssignmentAndNullableSchema`
- `TenantAuthorityTests.RestoredTenantSessionFamiliesRequireOfflineInvalidation`
- `RefreshLifecycleTests.RestoredSnapshotRequiresOfflineInvalidationBeforeReopeningTraffic`

[Hồ sơ local](closeout.md) ghi nhận `LOCAL_VERIFIED` trên source `14084b74b3fdc462698035234b9bb71dc4bfac94`, SQL Server 2017, với 337/337 integration gồm bốn ca restore explicit. [Provenance](receipts/provenance.json) và [manifest](receipts/manifest.json) tiếp tục mô tả đúng lượt chạy local đó.

Kết quả CI trên trang này áp dụng cho commit merge PR #12. Kết quả của PR remediation được ghi riêng theo SHA trong PR. Activation cho traffic ngoài fixture chưa được phê duyệt. [Phạm vi kiểm chứng phát hành](../../tenancy/release-verification.md).

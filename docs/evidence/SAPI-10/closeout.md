# Closeout SAPI-10

## Phạm vi và trạng thái

- Draft [PR #39](https://github.com/chung6a8m/serenity-api/pull/39), base `main` tại `6c9ab0d871872f48fb766ddf2e92e50f10c1ec32`. Source thực thi tại `9742490cf12acc03f0a67c98c57dd766b9e84ce1`. Commit closeout chỉ sửa tài liệu.
- Trạng thái **IMPLEMENTED**. Xem [roadmap](../../roadmap/cached-reference-lookups.md), [ACC-CREF-001..018](../../verification/cached-reference-lookups-acceptance.md) và [contract](../../contracts/cached-reference-lookup-api.md).
- Kiểm chứng ngày 06/12/2026, UTC+07:00. Windows 11 10.0.26300 x64, .NET SDK 10.0.404/runtime 10.0.15, Serenity/sergen 10.12.0, OpenIddict 7.10.1, Node 26.13.1, Chrome 158.0.8127.108. SQL Server local 14.0.2150.2 qua TCP trên database synthetic. CI sử dụng Ubuntu 24.04 và SQL Server 2022 theo digest ghim trong workflow.
- **CI_VERIFIED** trên source SHA. Ubuntu 24.04 và SQL Server 16.0.4305.5 Developer Edition, image digest `sha256:cf8f0ab2ebe61feec2eed2629061a07d247f791c2a8ddda74a4ac9f06a291718`. Build, OpenAPI, SDK, web probe và suite SQL đều thành công. SQL integration 308 PASS, 1 explicit skip. [Bootstrap CI](https://github.com/chung6a8m/serenity-api/actions/runs/47612938278) · [Artifact sapi-bootstrap](https://github.com/chung6a8m/serenity-api/actions/runs/47612938278/artifacts/15971853354).

## Kết quả local

| ID | Kết quả | Quan sát |
| --- | --- | --- |
| ACC-CREF-001 | PASS / LOCAL_VERIFIED | Baseline 1.9.0 chạy 13 test Lookup và 6 test Permission Tree. Candidate kiểm tra cùng các đường HTTP và OpenAPI. Comparator chỉ thêm đường Role/Reference và hai schema. |
| ACC-CREF-002 | PASS / LOCAL_VERIFIED | HTTP chỉ có RoleId/RoleName, inventory kiểm cả GET/POST cho Warehouse/User/Permission Reference và generic Lookup đóng. |
| ACC-CREF-003 | PASS / LOCAL_VERIFIED | SQL dùng TOP 501 với timeout 5 giây, fixture 0/1/3/500/501. HTTP trả đủ khi 0/500, trả 409 ReferenceCatalogTooLarge ở 501 và không trả trang cắt. |
| ACC-CREF-004 | PASS / LOCAL_VERIFIED | SHA-256 empty/Unicode khớp hai golden tính độc lập bằng Node Buffer. Create/Rename/Delete đổi kết quả. UserRole và RolePermission giữ revision. TestServer mới đọc lại SQL và trả cùng revision. |
| ACC-CREF-005 | PASS / LOCAL_VERIFIED | Cold một Role SELECT, warm kể cả matching revision thêm 0 Role SELECT. SQL authority vẫn chạy. Khi refill bị giữ tại barrier, request thứ hai chờ cùng loader. |
| ACC-CREF-006 | PASS / LOCAL_VERIFIED | Commit Create/Update/Delete làm sạch cache. Logger fault được inject trong callback sau commit, SQL xác nhận Delete thành công và hai request kế tiếp đều nạp từ SQL. |
| ACC-CREF-007 | PASS / LOCAL_VERIFIED | No-op rename, version conflict, Delete lỗi FK và rollback SQL không công bố dữ liệu chưa commit. HTTP dùng lại revision và Role SELECT không tăng cho các mutation không đổi projection. |
| ACC-CREF-008 | PASS / LOCAL_VERIFIED | SQL báo snapshot isolation OFF/RCSI False. DMV chứng minh SELECT với TABLOCK, HOLDLOCK chờ writer đang Rename, Delete và Create ở 500→501. Commit thấy overflow, rollback lần ghi sau vẫn thấy overflow. Barrier riêng giữ kết quả SQL cũ qua một commit API và xác nhận refill đọc lại trước khi công bố. |
| ACC-CREF-009 | PASS / LOCAL_VERIFIED | Fake clock tại 59/60 giây. Khóa độc quyền bảng Roles gây timeout SQL thật và HTTP 503. Snapshot quá TTL không được trả lại, đọc phục hồi sau rollback. |
| ACC-CREF-010 | PASS / LOCAL_VERIFIED | DML synthetic ngoài API giữ revision cũ trong TTL, lần đọc tại 60 giây thấy SQL mới. Host mới/explicit invalidation đã kiểm, không có public flush. |
| ACC-CREF-011 | PASS / LOCAL_VERIFIED | Anonymous và cookie-only 401. Bearer A + cookie B dùng quyền A. |
| ACC-CREF-012 | PASS / LOCAL_VERIFIED | A và B được cùng projection. Thu hồi quyền của B, bearer B nhận 403 ngay cả khi có cookie A. A vẫn nhận matching revision. |
| ACC-CREF-013 | PASS / LOCAL_VERIFIED | Mất quyền loại operation khỏi /me và trả 403. Thu hồi phiên B và khóa tài khoản A trả 401 với cùng token và revision. Matrix kiểm cả 23 operation Administration. |
| ACC-CREF-014 | PASS / LOCAL_VERIFIED | Fake clock 30 giây, token provider xoay bearer trong cùng context, single-flight, A→B→A với late success và late 403, explicit clear/logout, 401/403 và 409/503. Cả hai helper chỉ dùng bộ nhớ và xử lý Unchanged thiếu dữ liệu bằng một lần tải full. |
| ACC-CREF-015 | PASS / LOCAL_VERIFIED | 400/405/413/415 đúng boundary, printable revision lạ trả full, revision null/rỗng hợp lệ. Invalid/denied không phát Role SELECT. |
| ACC-CREF-016 | PASS / LOCAL_VERIFIED | Host export byte-for-byte, matrix /me, contract transition và SDK regeneration check. Hai consumer độc lập cài `.tgz`/`.nupkg` 1.10.0, gọi endpoint và helper qua Kestrel HTTPS. |
| ACC-CREF-017 | PASS / LOCAL_VERIFIED | Profile đóng 404, DynamicData và DynJS 404 cả GET/POST. Diff giữ nguyên package pin, migration và upstream core. |
| ACC-CREF-018 | PASS / LOCAL_VERIFIED | Một snapshot bounded per host. SDK gặp 409 rồi gọi Role/Lookup có phân trang. TestServer mới đọc từ DB trước khi báo Unchanged. Phép đo thấy warm bỏ được một lần đọc danh mục Role. |

## Phép đo SQL synthetic

| Kịch bản | Role SELECT tăng thêm | Thời gian local |
| --- | ---: | ---: |
| Cold, 0 rows | 1 | 2,20 ms |
| Warm, matching revision | 0 | 0,51 ms |
| Refresh tại TTL 60 giây | 1 | 2,16 ms |
| Sau invalidation, 500 rows | 1 | 40,09 ms, gồm seed |
| Overflow sau commit cạnh tranh, 501 rows | 1 | 30,69 ms, gồm chờ khóa |

Số đo là lần chạy đơn, dùng để đối chiếu số lệnh Role SELECT. Auth SQL vẫn phát sinh độc lập. Writer có thể khiến một lần đọc cold phải chờ shared lock, như test overflow đã ghi nhận.

## Tái lập

```powershell
dotnet tool restore
dotnet restore SerenityApi.slnx --locked-mode
dotnet build SerenityApi.slnx --no-restore
dotnet test --project tests/SerenityApi.IntegrationTests/SerenityApi.IntegrationTests.csproj --no-restore --no-build
dotnet test --project tests/SerenityApi.SdkTests/SerenityApi.SdkTests.csproj --no-restore --no-build
node --test scripts/api-contract.test.mjs
node scripts/api-contract.mjs check
node scripts/sdk-fixture.mjs check
npm --prefix clients/typescript-sdk ci --ignore-scripts
npm --prefix clients/typescript-sdk test
npm --prefix clients/web-probe ci --ignore-scripts
npm --prefix clients/web-probe run build
npm --prefix clients/web-probe test
node scripts/administration-client-proof.mjs clients/web-probe/node_modules/playwright-core
```

- Điều kiện SQL là `SAPI_SQL_TEST_CONNECTION` trỏ tới máy chủ synthetic có quyền tạo database. Cách cấu hình, lệnh host export và comparator có trong [bootstrap](../../operations/bootstrap.md). Baseline được build từ `git archive` của main nêu trên. Chạy riêng `-- --filter-method '*Lookup*'` và `-- --filter-class '*PermissionTree*'` trên baseline.
- Bộ test local chạy với output tách riêng dưới `artifacts/`. Hai ca khóa SQL chạy bằng xUnit standalone với `-class '*RoleReferenceSqlTests' -showLiveOutput -result-xml artifacts/sapi10-role-results.xml`. Build cuối local dùng `--artifacts-path artifacts/sapi10-final-build -p:RestoreLockedMode=true` và test .NET dùng cùng artifacts path. Các fixture sử dụng dữ liệu synthetic và không lưu token, password hay khóa bí mật vào bằng chứng.
- OpenAPI SHA-256 baseline `136d1075d050b9df9fdbcc97106bf1a6fb6dd07996161453f8c090a024630439`, candidate `212f8868d9747f66d021c97dab1b8750cd1e5a13146a94c8488aa938e7c66a0e`. [Transition](../../contracts/api-v1.transitions.json).
- Receipt local `sapi10-sql.txt` SHA-256 `d8b097957aa8c6ef2c7fe90cb7ea678c7d0cdcf22ea4d66b4e1d3421727e45f4`. `sapi10-final-packed.txt` SHA-256 `e09d2460253c02f44ea6865a570501a7a9f186043519ebf3d1d30963b25f1910`. `sapi10-baseline-http.txt` SHA-256 `9b38b84ad61b0441643d8bbf95fe5a810a0e1cea220165da702636c04ca1e816`.
- Kết quả SDK local 35 .NET, 30 TypeScript, 6 comparator và 4 web probe, đều PASS. Hai consumer đóng gói PASS qua HTTPS. SHA-256 gói TS `35e74d9ae38e0b59f7f7902baeb15a5510616974040517b1423ae5b78b03f561` và .NET `4e8aac8eb63b4a29c713cc4b6973e76c6e7275b0b0f66adbf51740826f0668f3`. Bộ integration toàn phần local trên source SHA có 308 PASS, 0 FAIL, 1 explicit skip. `sapi10-source-head-integration.txt` SHA-256 `08e83073a2781b0a29af830d0da3872bebb69e567bcbdcb4a62d6826e8c7d816`.

## Giới hạn và quyết định

Ca backup/restore `RestoredSnapshotRequiresOfflineInvalidationBeforeReopeningTraffic` được đánh dấu `[Fact(Explicit = true)]` trong suite hiện hữu, bị skip ở lượt mặc định local và CI. Hai ca SQL SAPI-10 dùng DMV để quan sát barrier, một transaction writer kết hợp ba loại mutation và một ca read-refill cạnh tranh với writer HTTP. Kiểm restart dùng TestServer mới với cùng database và một cache process-local mới. Multi-host và production deployment nằm ngoài phạm vi. Invalidation fault test đưa lỗi vào logger ngay sau generation fence trong callback. Kết quả SQL đã commit được kiểm độc lập, cache tiếp tục bypass đến khi host restart.

Review độc lập đã xác nhận thứ tự commit của Serenity và phát hiện hai điểm ở validation SDK/schema OpenAPI. Cả hai đã được sửa, kèm test cho response JSON thiếu `Unchanged`. Patch Serenity core **0**. PR giữ draft, chưa merge.

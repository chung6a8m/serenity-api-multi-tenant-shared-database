# Closeout SAPI-08 — Reusable Lookup Infrastructure

| Thuộc tính | Giá trị |
| --- | --- |
| PR | [#35](https://github.com/chung6a8m/serenity-api/pull/35), draft |
| Baseline | `d92c12fcb7a432cac4fa7d3fb18c5773f20969e3` |
| Source triển khai đã kiểm | `7c95c00080e960d37ff11eacd98dc2776231e6eb` |
| Trạng thái | VERIFIED ở phạm vi Development proof và managed host synthetic |
| Thời gian | 2026-12-06, Asia/Bangkok (UTC+07:00) |
| Tài liệu | [Acceptance](../../verification/reusable-lookups-acceptance.md) · [Contract](../../contracts/lookup-api.md) · [Endpoint inventory](endpoint-inventory.md) |

Warehouse và Role dùng chung `LookupExecutor` để kiểm input rồi chuyển query chuẩn hóa vào `ILookupSource<T>`. Warehouse giữ native List handler, `WarehouseReadScope`, projection ID/Name và Unicode scalar limit. Lookup ghim search vào `Code` và `Name` trong List handler. Role dùng chung câu truy vấn phân trang có tham số của Administration reader với projection chỉ gồm hai cột và fetch tối đa `Take + 1`. `AdminRoleLookup` vào operation catalog và OpenAPI 1.8.0. [ADR-004](../../decisions/ADR-004-reusable-lookup-api.md)

## Kết quả acceptance

| ID | Kết quả | Quan sát và test |
| --- | --- | --- |
| ACC-RLOOK-001 | PASS · LOCAL_VERIFIED | Bốn ca golden Warehouse pass trên cả baseline và candidate. 14 bản ghi request/response trùng byte khi so baseline với candidate. OpenAPI cũ trùng toàn bộ sau khi bỏ phần additive. [Specimens Warehouse](warehouse-http-golden.jsonl) |
| ACC-RLOOK-002 | PASS · SOURCE_REVIEWED + LOCAL_VERIFIED | Cả hai adapter dùng `LookupExecutor`. Tám ca `LookupQueryTests` và các ca HTTP/SQL chạy qua adapter thật. Trong archive synthetic, thêm `[QuickSearch]` vào `Note` làm oracle Warehouse fail trước guard và pass sau guard. |
| ACC-RLOOK-003 | PASS · LOCAL_VERIFIED | Warehouse và Role từ chối cookie-only, thiếu scope và thiếu permission. Role từ chối bearer sai ngay cả khi cookie hợp lệ; bearer đúng vẫn quyết định kết quả khi cookie thuộc user khác. `WarehouseLookupUsesBearerAndRequiresReadPermission`, `AdminRoleLookupUsesCurrentBearerScopePermissionAndSession`, capability matrix. |
| ACC-RLOOK-004 | PASS · LOCAL_VERIFIED | Hai owner có cùng quyền chạy A/B/A trên cùng search và paging; private hàng của B vắng ở A. `WarehouseLookupKeepsRecordScopeAcrossPagingAndWarmRequests`. |
| ACC-RLOOK-005 | PASS · LOCAL_VERIFIED | Xóa grant trong SQL đã commit rồi gọi bằng cùng bearer cho cả Warehouse và Role, nhận 403 và không phát lệnh lookup. Role biến mất khỏi `/me`; revoke-all rồi dùng lại bearer nhận 401. |
| ACC-RLOOK-006 | PASS · LOCAL_VERIFIED | 400 cho search dài, paging âm, fields lạ, JSON sai; 413 khi vượt 16 KiB/64 KiB. SQL observer không thấy business query cho input bị chặn. Role `Skip = int.MaxValue` trả 400, trần schema `2147483446` trả trang rỗng. Warehouse `Skip = int.MaxValue` trả trang rỗng. Role `Take = 0/501` cho trang 50/200. |
| ACC-RLOOK-007 | PASS · LOCAL_VERIFIED | `WarehouseLimitsApplyPagingAndCountsOnSqlServer` kiểm 205 Warehouse cùng tên qua hai trang theo ID, 200 + 5. Ba Role có tên riêng được seed theo thứ tự C/A/B rồi trả A/B và C với `More` đúng. |
| ACC-RLOOK-008 | PASS · LOCAL_VERIFIED | Role JSON trả đúng `RoleId` int32, `RoleName` string và paging envelope. Search Unicode theo tên và SQL projection đã kiểm trong `AdminRoleLookupPaginatesAnAllowlistedProjectionAndBoundsSqlCommands`. Schema xác nhận int32. |
| ACC-RLOOK-009 | PASS · LOCAL_VERIFIED | `EndpointInventoryTests` kiểm danh sách route/method, các đường DynJS/DynamicData và đường lookup chưa đăng ký trả 404 với GET/POST. |
| ACC-RLOOK-010 | PASS · LOCAL_VERIFIED | Export của host trùng byte snapshot. `OpenApiContractTests` và `OperationCapabilityMatrixTests` đối chiếu 31 operation, policy, giới hạn schema và `/me` trên các tier quản trị. |
| ACC-RLOOK-011 | PASS · LOCAL_VERIFIED | SDK TypeScript và .NET build, chạy suite và gọi cả hai lookup từ package độc lập 1.8.0 qua HTTPS. Managed TypeScript gọi Role Lookup bằng bearer đã refresh. Hai consumer kiểm error 400/403. |
| ACC-RLOOK-012 | PASS · LOCAL_VERIFIED | Profile đóng trả 404 cho POST Role Lookup. Profile Development proof chạy TestServer, managed Administration chạy Kestrel/Chrome/SQL. Role/List và API Warehouse cũ nằm trong hồi quy. |
| ACC-RLOOK-013 | PASS · SOURCE_REVIEWED + LOCAL_VERIFIED | 0 patch Serenity core, không thêm package/migration. SqlClient quan sát Role Lookup dùng đúng một SQL command với timeout 5 giây. Role/List vẫn có page + count và timeout mặc định 30 giây. Hai lookup dùng no-store và chịu kiểm fresh authority. |

## Chạy lại

Môi trường Windows x64 build 26300, .NET SDK 10.0.404 với .NET/ASP.NET Core 10.0.15, Node 26.13.1, Serenity/Serene nguồn tag `10.12.0` commit `96f7432b8a8616bc545c010dcc47346d38a6c21b`, OpenIddict 7.10.1, SqlClient 7.1.2. SQL Server 2017 Developer `14.0.2150.2`, collation `SQL_Latin1_General_CP1_CI_AS`. Chrome 158.0.8127.108 cho runner HTTPS. Dataset synthetic, dùng Windows Integrated Security và database riêng cho từng fixture. [Baseline upstream](../../references/upstream-baseline.md)

```powershell
dotnet tool restore
dotnet restore SerenityApi.slnx --locked-mode
dotnet build SerenityApi.slnx --no-restore
dotnet test --project tests/SerenityApi.IntegrationTests/SerenityApi.IntegrationTests.csproj --no-restore --no-build
dotnet test --project tests/SerenityApi.SdkTests/SerenityApi.SdkTests.csproj --no-restore --no-build
dotnet src/SerenityApi.Web/bin/Debug/net10.0/SerenityApi.Web.dll --export-openapi artifacts/sapi-08/final.openapi.json --environment Development --Authentication:EnableProofClient=true
node scripts/api-contract.mjs compare artifacts/sapi-08/baseline.openapi.json artifacts/sapi-08/final.openapi.json docs/contracts/api-v1.transitions.json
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

Đặt `SAPI_SQL_TEST_CONNECTION` theo [runbook SQL synthetic](../../operations/bootstrap.md) trước khi chạy integration. Lệnh golden trong archive baseline và candidate dùng cùng hai file test Warehouse và filter `--filter-method '*WarehouseLookup*' --filter-method '*WarehouseLimitsApplyPagingAndCountsOnSqlServer*'`. Capture dùng thêm oracle `WarehouseLookupBoundsSearchAndPaging` với recorder local ghi path, body synthetic, status, no-store, media type, response thành công và mã lỗi. Recorder chỉ chạy trong các source archive của hai SHA. File commit giữ một bản capture chung, chuẩn hóa LF. Không ghi header xác thực hoặc session.

## Evidence và giới hạn

- Build sạch, 0 warning/error. Integration 296 PASS, 0 FAIL, 1 explicit skip (297 tổng). .NET SDK 30/30, TypeScript SDK 24/24, web probe 4/4, comparator 6/6. Consumer Kestrel chạy xong cả hai luồng SDK. SHA-256 package npm `304aa53c394880fd5ec9dc475346fcdefdb07f5a1df6ddd08cbf9bcf9851e25c` và NuGet `ea06fc321aa8ab7b42c42972030040a99400269f5499d77faff3070b394f94fe`.
- OpenAPI export baseline SHA-256 `751378bbdd02d8f25782a43241ba5bc274cf92e8122b9f06bedabca1bcf98297`; candidate `01b41cf35b1ca197cff14d5638c1293a373acd229f14fcac4377580176ddaa51`. Comparator báo đúng một path và ba schema mới. Bản capture CRLF của baseline và candidate cùng SHA-256 `22c26df7a0a923aafdfdb63b0c4231078e3f6f11c14fbcccd2b7f7a6198f446f`.
- Raw logs local nằm trong `artifacts/sapi-08/`. [Manifest](local-receipts.sha256) ghi SHA-256 cho log và artifact được tham chiếu. CI lưu artifact bootstrap 14 ngày. [Run CI của source 7c95c00](https://github.com/chung6a8m/serenity-api/actions/runs/47591186578) và [checks của PR](https://github.com/chung6a8m/serenity-api/pull/35/checks) tách provenance CI khỏi kết quả local. Run source đã pass build, export OpenAPI, SDK/web probe và suite SQL Server 2022 synthetic.
- Review độc lập ở `89fc54b059e1d3383774f0f0f21a7e31f537d8b4` không có Critical/Important findings. Hai sửa tài liệu làm rõ giới hạn Unicode Warehouse và phiên bản package SDK. Kiểm generator sau review phát hiện BOM của C# generated file bị bỏ trong bước chuẩn hóa encoding. Commit `364a721` phục hồi đúng output của generator. Khi đối chiếu lại ADR, commit `7c95c00` thêm guard giới hạn cột QuickSearch cho Warehouse Lookup. Lượt red/green chạy filter `--filter-method '*WarehouseLookupKeepsRecordScopeAcrossPagingAndWarmRequests*'` với cùng một archive synthetic có `[QuickSearch]` trên `Note`. Warehouse/List tiếp tục dùng luồng QuickSearch hiện hữu. [Run CI phát hiện lệch](https://github.com/chung6a8m/serenity-api/actions/runs/47590191875)
- Case restore snapshot `RestoredSnapshotRequiresOfflineInvalidationBeforeReopeningTraffic` có `Fact(Explicit = true)` và nằm ngoài suite mặc định. Kết quả skip được giữ riêng. Production rollout và chứng nhận topology production nằm ngoài phạm vi SAPI-08.

Evidence runtime gắn với commit source đã nêu. Commit closeout chỉ bổ sung tài liệu/receipt. Trạng thái branch và checks của PR được theo dõi tại [PR #35](https://github.com/chung6a8m/serenity-api/pull/35/checks).

## Xử lý review PR #35

- Role Lookup dùng quy tắc 100 Unicode scalar values trước khi trim, đồng nhất với `maxLength`. Kiểm chứng trước bản sửa cho thấy OpenAPI chấp nhận chuỗi supplementary Unicode có 100 scalar values còn HTTP trả 400. Sau bản sửa HTTP trả 200 ở 100 scalar values và 400 ở 101. `AdminRoleList` vẫn áp giới hạn UTF-16 hiện hữu. [JSON Schema 2020-12](https://json-schema.org/draft/2020-12/json-schema-validation.html#name-maxlength) · [Finding P2](https://github.com/chung6a8m/serenity-api/pull/35#discussion_r4814412900)
- Đã regenerate OpenAPI và cả hai SDK. Export mới có SHA-256 `2fddb6cffb2df813da373071bc1a9d491e83071f58cf439d7ec8cba4b5512f38`. Comparator với main vẫn báo một path và ba schema bổ sung. [Artifact OpenAPI](../../contracts/api-v1.openapi.json)
- Đọc `.nuspec` từ `SerenityApi.Sdk.1.8.0.nupkg` xác nhận cả version lẫn description là 1.8.0. SHA-256 của package kiểm tra là `29e09edd0ca3957ecb6289327d28b88cada34de25af0db6723df2dcef28b73d5`. [Finding P3](https://github.com/chung6a8m/serenity-api/pull/35#discussion_r4814412903)
- SQL Server synthetic đã chạy 7/7 test cho Role Lookup, Warehouse Lookup, paging và OpenAPI. Sáu test contract, generator check và SDK fixture check đã pass. Manifest ghi thêm log tái hiện, lượt pass và metadata gói. [Checks của PR](https://github.com/chung6a8m/serenity-api/pull/35/checks)

# MTSD-06 — Release verification local

Source kiểm chứng `14084b74b3fdc462698035234b9bb71dc4bfac94`, tree `d7ed05034f1ef8bb50bc065d5c8e81945822440f`. Base MTSD `be1552d073070db712e956f0de3204a06fd3b936`. Baseline nguồn pin `288a1c714e9f9d206705ef6227654c017e6a33fd`. Windows x64 `10.0.26300`, SQL Server 2017 Developer `14.0.2150.2`, .NET SDK `10.0.404`, runtime `10.0.15`, OpenIddict `7.10.1`, Node `26.13.1`, Chrome `158.0.8127.108`. Ngày 2026-12-06 theo Asia/Bangkok. [Phạm vi phát hành](../../tenancy/release-verification.md) · [Provenance và digest](receipts/provenance.json).

## Kiểm chứng

Set `SAPI_SQL_TEST_CONNECTION` tới SQL Server synthetic với quyền tạo/xóa database, backup/restore và đọc execution plan/DMV. Lượt E2E dùng Windows integrated authentication trên localhost và chứng thư .NET Development tin cậy. Các phép thử chạy trong database riêng.

```powershell
$artifactDir = Join-Path $env:TEMP 'mtsd-06-proof'
dotnet build SerenityApi.slnx --artifacts-path $artifactDir -p:RestoreLockedMode=true
$testDll = Join-Path $artifactDir 'bin/SerenityApi.IntegrationTests/debug/SerenityApi.IntegrationTests.dll'
dotnet $testDll -explicit on -noColor -showLiveOutput -result-xml (Join-Path $artifactDir '06-integration.xml')
dotnet (Join-Path $artifactDir 'bin/SerenityApi.SdkTests/debug/SerenityApi.SdkTests.dll') -noColor
npm --prefix clients/typescript-sdk test
npm --prefix clients/web-probe test
node --test scripts/api-contract.test.mjs
node scripts/api-contract.mjs check
node scripts/api-contract.mjs check-v2
dotnet publish src/SerenityApi.Web/SerenityApi.Web.csproj --configuration Release --artifacts-path $artifactDir -p:RestoreLockedMode=true
dotnet build clients/dotnet-probe/SerenityApi.DotnetProbe.csproj --configuration Release --artifacts-path $artifactDir -p:RestoreLockedMode=true
$env:MTSD_HOST_DLL = Join-Path $artifactDir 'publish/SerenityApi.Web/release/SerenityApi.Web.dll'
$env:MTSD_NATIVE_DLL = Join-Path $artifactDir 'bin/SerenityApi.DotnetProbe/release/SerenityApi.DotnetProbe.dll'
dotnet $env:MTSD_HOST_DLL --export-openapi (Join-Path $artifactDir 'api-v1.export.json') --environment Development --Authentication:EnableProofClient=true --Authentication:EnableTenantProof=true
dotnet $env:MTSD_HOST_DLL --export-openapi-v2 (Join-Path $artifactDir 'api-v2.export.json') --environment Development --Authentication:EnableProofClient=true --Authentication:EnableTenantProof=true --Warehouse:EnableTenantCutover=true
node scripts/tenant-client-proof.mjs --cutover
```

**LOCAL_VERIFIED** trên SQL Server 2017 thật. Build locked và publish Release thành công. Integration đạt **337/337**, gồm bốn ca restore explicit, 0 fail, 0 skip. .NET SDK đạt 35/35, TypeScript SDK 32/32, web 4/4 và tooling 6/6. Hai luồng Chrome và .NET native trên bản Release đã cutover đạt. [Bản ghi SQL, HTTP và client](receipts/local-sql2017.json) · [Manifest](receipts/manifest.json).

- MT-HTTP-01 và MT-OPS-03 kiểm kê method/path trên default, proof v1, managed, tenant proof và tenant cutover. Các bề mặt đã đóng trả 404 theo GET/POST. Tenant routes trả 401 khi không có bearer. Preflight `/api/v2/me` cho phép `X-Tenant-Id` từ origin proof. Host legacy trỏ vào schema cutover trả readiness 503.
- MT-DB-04 và MT-OPS-01 ghi nhận backup/restore SQL thật, `DBCC CHECKDB`, checksum trước/sau và invalidation offline. Trước khi chạy gate, TestServer cách ly tái hiện token snapshot đã bị thu hồi trên nguồn. Sau gate, access token A/B trả 401, refresh trả `invalid_grant` và authorization mới thành công.
- MT-OPS-01 kiểm tải với 8.000 Warehouse rows. Hai lượt 24 Lookup song song qua một lần restart. Query plan SQL riêng dùng `Index Seek` trên `IX_Warehouses_Tenant_Name`. Baseline cho phép so logical reads là cùng truy vấn đại diện ép clustered index. Oracle này độc lập với kiểm tra HTTP, không suy ra SLA hoặc plan do Serenity phát sinh.
- MT-ADMIN-01 và MT-ADMIN-03 có đối chứng 8 mutation đồng thời cùng tenant. SQL giữ đủ 8 role, 8 revision và 8 audit rows. Readiness tenant kiểm quyền DML phục vụ Administration.
- MT-SDK-01 đối chiếu OpenAPI v1/v2 theo byte, generated files và payload `/me`. Bản Release chạy lệnh cutover `1500` và `1700` trên SQL synthetic trước khi Chrome và .NET loopback đăng nhập lần lượt A/B. Warehouse Lookup trả số hàng 1 và 2, Chrome xóa draft khi chuyển.

## CI sau merge PR #12

`CI_VERIFIED` tại commit merge `8dd7f013024399a8efa7045fe292159bb64bed4d`. GitHub Actions đạt 333 PASS, 0 FAIL và 4 `EXPLICIT_NOT_RUN_IN_CI` trong 337 integration tests. Phạm vi và số liệu của lượt chạy này được ghi riêng. [Hồ sơ CI sau merge](post-merge-verification.md).

## Quyết định activation

Development proof và cutover phục vụ database synthetic tại máy. Default và managed giữ v2 đóng. Hồ sơ synthetic không xác nhận tải production, mapping legacy của database thật hoặc rollout ngoài fixture. Serenity packages giữ nguyên pin và phần triển khai nằm trong mã ứng dụng.

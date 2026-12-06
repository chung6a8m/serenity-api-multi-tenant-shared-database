# MTSD-05 — OpenAPI v2 và tenant clients

**LOCAL_VERIFIED** trong Development proof trên source `a66d825c7daeaf6686f2af38bb93aae199d73cca`. Local ngày 2026-12-06 theo Asia/Bangkok. Windows x64 `10.0.26300`, SQL Server 2017 Developer `14.0.2150.2`, .NET SDK `10.0.404`, runtime `10.0.15`, OpenIddict `7.10.1`, Node `26.13.1`, Chrome `158.0.8127.108`. [OpenAPI v2](../../contracts/api-v2.openapi.json).

```powershell
$artifactDir = Join-Path $env:TEMP 'mtsd-05-local'
dotnet build SerenityApi.slnx --artifacts-path $artifactDir -p:RestoreLockedMode=true
$env:MTSD_HOST_DLL = Join-Path $artifactDir 'bin/SerenityApi.Web/debug/SerenityApi.Web.dll'
$env:MTSD_NATIVE_DLL = Join-Path $artifactDir 'bin/SerenityApi.DotnetProbe/debug/SerenityApi.DotnetProbe.dll'
dotnet $env:MTSD_HOST_DLL --export-openapi-v2 docs/contracts/api-v2.openapi.json --environment Development --Authentication:EnableProofClient=true --Authentication:EnableTenantProof=true --Warehouse:EnableTenantCutover=true
node scripts/api-contract.mjs check
node scripts/api-contract.mjs check-v2
node --test scripts/api-contract.test.mjs
npm --prefix clients/typescript-sdk test
npm --prefix clients/web-probe test
dotnet (Join-Path $artifactDir 'bin/SerenityApi.SdkTests/debug/SerenityApi.SdkTests.dll') -noColor
dotnet (Join-Path $artifactDir 'bin/SerenityApi.IntegrationTests/debug/SerenityApi.IntegrationTests.dll') -class SerenityApi.IntegrationTests.TenantAuthorityTests -class SerenityApi.IntegrationTests.OpenApiContractTests -noColor
node scripts/tenant-client-proof.mjs
```

SQL tests dùng `SAPI_SQL_TEST_CONNECTION` trỏ SQL synthetic. E2E tạo và xóa database synthetic riêng, dùng SQL Server localhost với tài khoản Windows được phép tạo database, Chrome và chứng thư Development đáng tin cậy. Build 0 lỗi, 0 cảnh báo. Xác thực OpenAPI/tenant đạt 18/18, .NET SDK 35/35, TypeScript SDK 32/32, web 4/4 và tooling 6/6. Hai SDK generated khớp file hợp đồng tương ứng. [Bản ghi HTTP và client](receipts/local-sql2017.json) · [Manifest](receipts/manifest.json).

MT-SDK-01 dùng cùng user để đăng nhập tenant A và B qua hai authorization code flow S256. Chrome gọi `/api/v2/me` và Warehouse Lookup bằng v2 SDK với 200 ở cả hai tenant, đọc đúng 1 và 2 row, và xóa draft khi chuyển tenant. .NET native qua callback loopback trả cùng số row với v2 SDK. TestServer xác nhận schema của `/me` và từ chối profile được đọc với kỳ vọng tenant sai. Contract chỉ quảng bá Warehouse mutations khi profile cutover đăng ký chúng, và đánh dấu yêu cầu có ghi là không tự replay.

Browser và native probes kiểm profile và Lookup. Warehouse mutation chạy trong SQL/TestServer suite. Production activation và CI final HEAD chưa được kiểm chứng ở increment này.

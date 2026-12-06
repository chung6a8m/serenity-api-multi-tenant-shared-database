# SAPI-07B — User lifecycle commands

`LOCAL_VERIFIED` ngày 05/12/2026 ICT trên source `24ebd2a0adb12184ede2597d29e4402d5ba6d468`, nhánh `codex/administration-user-lifecycle`. Windows x64 10.0.26300, .NET SDK 10.0.404, runtime 10.0.15, Node 26.13.1 và SQL Server 14.0.2150.2 với Integrated Security. Database riêng cho test synthetic.

- HTTP Create tạo credential modern và người dùng đăng nhập được. Sparse Update giữ Email bị omit, từ chối Roles và từ chối Version cũ. Tên superadmin reserved bị từ chối.
- SetPassword rollback cả Version, credential và access authority khi audit INSERT thất bại trong SQL. Lần thành công từ chối access, refresh, authorization code và browser cookie cũ.
- Hai superadmin deactivate lẫn nhau đồng thời. Một giao dịch thành công, caller bị deactivate nhận 401 và SQL còn một root active. Rename root và self-disable trả 403.
- Contract 1.5.0 có bốn command và `x-safe-to-replay=false`. .NET credential DTO không in password trong `ToString()`. TS test SetPassword gửi đúng một lần khi mất response. [Contract quản trị](../../contracts/administration-api.md#vòng-đời-user)

```powershell
dotnet build SerenityApi.slnx --no-restore
dotnet test --project tests/SerenityApi.IntegrationTests/SerenityApi.IntegrationTests.csproj --no-build --no-restore -- --filter-class '*AdministrationUser*'
dotnet test --project tests/SerenityApi.SdkTests/SerenityApi.SdkTests.csproj --no-build --no-restore
npm --prefix clients/typescript-sdk test
npm --prefix clients/web-probe test
node --test scripts/api-contract.test.mjs
node scripts/api-contract.mjs check
```

Targeted User security/lifecycle 2 PASS. .NET SDK 30/30, TypeScript SDK 23/23, web probe 4/4, contract tooling 6/6. Host OpenAPI export byte-match và transition qua comparison tool. Proof lost ACK ở command dùng TypeScript transport với kết nối bị ngắt trong fixture. Full-path packed consumer proof thuộc SAPI-07E.

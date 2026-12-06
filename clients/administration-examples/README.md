# Chạy consumer độc lập từ SDK đã đóng gói

Lên môi trường Windows có .NET SDK/Node đúng pin, SQL Server theo Windows Integrated Security, `sqlcmd`, OpenSSL, Chrome, HTTPS dev certificate đã được trust và `playwright-core@1.57.0`. Các lệnh chạy từ repository root.

```powershell
dotnet restore SerenityApi.slnx --locked-mode
dotnet build SerenityApi.slnx --no-restore
npm --prefix clients/typescript-sdk ci --ignore-scripts
$sapiPlaywright = Join-Path $env:TEMP 'sapi-00b-playwright/node_modules/playwright-core'
node scripts/administration-client-proof.mjs $sapiPlaywright
```

Runner đóng gói `serenity-api-sdk-1.10.0.tgz` và `SerenityApi.Sdk.1.10.0.nupkg`. Hai consumer được copy sang thư mục tạm và restore từ artifact local. Chúng reference SDK đóng gói và kiểm tra Role Reference đầy đủ, `KnownRevision`, helper in-memory, Permission Tree và tập permission của role qua HTTPS. Runner cũng kiểm tra overflow 409 và fallback phân trang trên danh mục synthetic trên 500 Role. Runner dùng bản source archive của SHA lập kế hoạch `d6777f65fff3ae0509e074bcf70928e5affda572` cho legacy migration, nâng schema trên database synthetic, adopt singular registration và kiểm giữ membership/quyền cũ.

Managed Kestrel tiếp nhận PKCE và refresh. Driver Chrome chạy PKCE cho account synthetic theo đăng ký Web của TypeScript và đăng ký Native loopback của .NET. Hai consumer sử dụng token này ở tiến trình riêng. Driver chuyển credential test bằng environment/pipe riêng và in kết quả đã lược bỏ secrets. Cả hai consumer gọi SDK từ `/me` đến User/Role, membership, grant/deny/inherit, revoke và cleanup. Cả hai gọi Warehouse Lookup với bearer có Warehouse scope và Role Lookup với bearer quản trị. Ca Role Lookup xác nhận kiểu RoleId, phân trang, lỗi `400` khi Skip vượt giới hạn và `403` với bearer chỉ có Warehouse scope. TypeScript runner cắt acknowledgement sau response thành công và SQL kiểm đúng số lần commit. .NET integration fixture cắt acknowledgement sau khi đã nhận response của host tạo từ cùng source. Các cơ chế proof thuộc phạm vi synthetic.

Xem [API quản trị](../../docs/contracts/administration-api.md) và [runbook đăng ký client](../../docs/operations/managed-clients.md).

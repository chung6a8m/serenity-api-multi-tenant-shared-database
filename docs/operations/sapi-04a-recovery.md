# Vận hành và phục hồi một host

Các lệnh bên dưới dùng PowerShell từ thư mục repository. Diễn tập dùng một SQL Server và dữ liệu synthetic. Công cụ, hệ điều hành, phiên bản SQL và kết quả của mỗi lần chạy được ghi trong hồ sơ evidence. [Chính sách evidence](../verification/evidence-policy.md)

## Publish, migration và start

```powershell
./scripts/Publish-SapiHost.ps1
$sapiPackage = './artifacts/sapi-04a'
$sapiPublish = Join-Path $sapiPackage 'publish'
$sapiHost = Join-Path $sapiPublish 'SerenityApi.Web.dll'
$sapiManifest = Get-Content -LiteralPath (Join-Path $sapiPackage 'package-manifest.json') -Encoding UTF8 -Raw | ConvertFrom-Json
foreach ($sapiFile in $sapiManifest.files) {
    $sapiHash = Get-FileHash -LiteralPath (Join-Path $sapiPublish $sapiFile.path) -Algorithm SHA256 -ErrorAction Stop
    if ($sapiHash.Hash -ine $sapiFile.sha256) { throw "Package hash mismatch for $($sapiFile.path)." }
}
```

Giữ manifest cùng bản publish. Kiểm tra commit nguồn, SDK/runtime, lock file và hash khi copy hoặc triển khai. Đặt connection string, các file chứng chỉ và secret qua cấu hình cục bộ được giới hạn quyền. Role migration phải sửa được schema. Host khi phục vụ dùng identity có quyền runtime, không dùng quyền migration.

| Cấu hình môi trường | Giá trị |
| --- | --- |
| `ASPNETCORE_ENVIRONMENT` | `Production` cho managed profile |
| `Authentication__EnableManagedHost` | `true` để bật managed profile |
| `ConnectionStrings__Default__ProviderName` | `Microsoft.Data.SqlClient` |
| `ConnectionStrings__Default__ConnectionString` | Một database cho business, account state, family guard và schema OpenIddict |
| `Authentication__Keys__Signing__0__Path`, `...__Password` | PFX ký token, khóa riêng RSA có usage DigitalSignature |
| `Authentication__Keys__Encryption__0__Path`, `...__Password` | PFX mã hóa token, khóa riêng RSA có usage KeyEncipherment |
| `Authentication__Keys__DataProtection__Directory` | Thư mục key ring bền vững, tạo trước và giới hạn quyền |
| `Authentication__Keys__DataProtection__ApplicationName` | Giá trị ổn định theo ứng dụng và môi trường |
| `Authentication__Keys__DataProtection__Certificates__0__Path`, `...__Password` | PFX bọc key ring, tách khỏi các PFX của OpenIddict |
| `Authentication__Keys__DataProtection__AllowCreateKeyRing` | `true` chỉ lúc provision ring mới có chủ đích, sau đó trả về `false` |
| `Authentication:Clients` | Manifest managed Web và Native. [Cấu hình và nâng cấp client đơn](managed-clients.md). |

Các đường dẫn PFX tuyệt đối và nằm ngoài bản publish. RSA tối thiểu 2048 bit. Cấp quyền đọc PFX cho identity chạy host và quyền đọc/ghi key ring cho đúng identity. Lưu PFX, mật khẩu bọc và key ring trong các kho được quản lý. Chứng chỉ TLS của Kestrel được cấu hình riêng. Giữ nguyên issuer/host công khai qua restart. SPA managed dùng cùng origin cho ứng dụng web và callback. Policy Development giữ riêng origin của probe.

```powershell
dotnet $sapiHost --migrate
if ($LASTEXITCODE -ne 0) { throw 'Migration failed. Keep ingress closed.' }
dotnet $sapiHost --reconcile-clients plan
# Review the planned changes before applying.
dotnet $sapiHost --reconcile-clients apply
if ($LASTEXITCODE -ne 0) { throw 'Reconcile failed. Keep ingress closed.' }
dotnet $sapiHost --urls https://localhost:5081
```

Ví dụ start dùng HTTPS cục bộ có TLS certificate được tin cậy. Chạy migration đúng một lần ở mỗi rollout trước khi nhận request. FluentMigrator áp dụng DefaultDB trước, sau đó EF Core áp dụng `auth` và seed scope. Quản lý manifest client bằng reconcile. Đối chiếu `dbo.VersionInfo` và `auth.__EFMigrationsHistory` trước và sau. Phục hồi dữ liệu đời cũ dùng cùng thứ tự khi nguồn đã được kiểm tra tương thích. Khi migration lỗi, giữ ingress đóng và chẩn đoán history trước khi chạy lại. [Bootstrap baseline](bootstrap.md)

Ở terminal khác kiểm tra liveness và readiness. Khi cấp phát key ring ban đầu, xác nhận có key XML đã bọc trong thư mục trước khi đặt `AllowCreateKeyRing=false` và restart. Giữ log có quyền đọc hạn chế theo service identity và nhóm vận hành.

```powershell
curl.exe --fail https://localhost:5081/health/live
curl.exe --fail https://localhost:5081/health/ready
```

Key ring managed chỉ nhận XML đã được bọc bằng certificate. Khi chuyển từ ring Development chưa bọc, cấp phát ring mới và yêu cầu đăng nhập lại trong đợt chuyển đổi. Thay đổi certificate bọc chỉ áp dụng cho XML tạo sau đó. [Định dạng key ring ASP.NET Core](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/implementation/key-storage-format?view=aspnetcore-10.0)

## Restart và thay khóa định kỳ

1. Ghi mốc UTC của lần cuối host phát hành bằng khóa cũ, fingerprint công khai của từng credential và origin deadline của phiên kiểm tra. Giữ cùng dữ liệu SQL, thư mục Data Protection, application name, issuer và secrets khi restart thông thường.
2. Chuẩn bị cặp ký/mã hóa mới, certificate còn hiệu lực và có `NotAfter` muộn hơn các khóa đang chồng lấn. Đưa cặp mới vào index 0, đẩy cặp cũ sang index kế tiếp. Restart và xác nhận host phát hành bằng cặp mới, vẫn chấp nhận credential cũ còn hạn và từ chối credential đã revoke. [OpenIddict chọn credential ký và mã hóa](https://documentation.openiddict.com/configuration/encryption-and-signing-credentials.html)
3. Giữ overlap đến khi hết cửa sổ hiệu lực lớn nhất đủ cho artifact cấp lần cuối bằng khóa cũ. Phiên có absolute lifetime 30 ngày, access 5 phút và refresh idle 7 ngày. Cộng khoảng lệch clock theo quyết định vận hành. Nếu certificate cũ sắp hết hiệu lực trước mốc an toàn, xử lý rollover sớm hoặc đăng nhập lại có chủ đích theo incident plan. Khi đủ điều kiện, bỏ entry cũ và restart. Đối chiếu cấu hình chạy và kiểm chứng token không còn giải mã/xác minh qua credential đã bỏ.
4. Tách rollover Data Protection. Đặt certificate bọc mới ở index 0 và giữ các certificate cũ cần để mở XML đã bọc. Key DP hết hiệu lực phát hành vẫn có thể giải mã cookie hợp lệ. Chỉ bỏ wrapping certificate sau khi các XML còn cần đều đọc được qua certificate được giữ hoặc sau một lần invalidation toàn bộ cookie đã chủ đích. [Quản lý key ring của ASP.NET Core](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/implementation/key-management?view=aspnetcore-10.0)
5. Theo dõi `/health/ready`, lỗi đọc key và lỗi SQL sau restart. Xác nhận cookie còn hạn, access/refresh còn hạn, phiên revoke và queue pending. Không giảm TTL hoặc bỏ guard để giải quyết lỗi chuyển khóa. [Vòng đời xác thực](../security/authentication-lifecycle.md)

Đưa khóa đã được loại khỏi overlap sang kho archival có ACL, kèm retention và mốc xóa. Không tái đưa khóa đã thu hồi do sự cố trở lại cấu hình chạy. Retention của family tombstone, audit, backup và các khóa bảo vệ backup phụ thuộc cửa sổ khôi phục, absolute lifetime và quy định môi trường. Cần ghi mốc cuối cùng và người chịu trách nhiệm trước khi dọn.

## Backup nhất quán

Sao lưu một database để business, membership, account revision, browser login, family guard và OpenIddict cùng điểm phục hồi. Giữ backup kiểm tra checksum, bản lưu PFX đã biết fingerprint, DP key ring, certificate bọc ring và cấu hình theo release trong các kho hạn chế quyền. Bảo mật bản sao theo quyền của dữ liệu gốc. Ghi source SHA, UTC của backup, watermark SQL/LSN và các sự kiện bảo mật phát sinh sau watermark vào hồ sơ ngoài database. Không đưa backup, key XML, password/hash hoặc token vào evidence công khai.

Ví dụ với SQL Server cục bộ, dùng integrated security và tên database/đường dẫn synthetic đã thay đúng. `DISK` là đường dẫn trên SQL Server, với quyền ghi cho dịch vụ SQL.

```sql
BACKUP DATABASE [SapiSourceSynthetic]
  TO DISK = N'C:\SapiBackup\sapi-synthetic.bak'
  WITH COPY_ONLY, CHECKSUM;
RESTORE VERIFYONLY FROM DISK = N'C:\SapiBackup\sapi-synthetic.bak' WITH CHECKSUM;
RESTORE FILELISTONLY FROM DISK = N'C:\SapiBackup\sapi-synthetic.bak';
```

## Restore từ snapshot cũ

1. Đóng ingress và dừng toàn bộ host, worker và writer có thể chạm vào dữ liệu cần phục hồi. Khôi phục vào database mới trên môi trường cô lập, không ghi đè nguồn. Dùng logical file names từ `RESTORE FILELISTONLY`. Giữ các source backup và key artifacts sẵn sàng cho đối chiếu.

   ```sql
   RESTORE DATABASE [SapiRestoredSynthetic]
     FROM DISK = N'C:\SapiBackup\sapi-synthetic.bak'
     WITH CHECKSUM,
     MOVE N'SapiSourceSynthetic' TO N'C:\SapiSqlData\SapiRestoredSynthetic.mdf',
     MOVE N'SapiSourceSynthetic_log' TO N'C:\SapiSqlData\SapiRestoredSynthetic.ldf';
   DBCC CHECKDB (N'SapiRestoredSynthetic') WITH NO_INFOMSGS;
   ```

2. Đối chiếu watermark backup với sự kiện sau backup bằng hồ sơ nằm ngoài database. Reconcile các thay đổi bảo mật đã mất, gồm account bị vô hiệu hóa/xóa, reset mật khẩu, roles/permissions và client đăng ký. Nếu không xác định được trạng thái an toàn mới nhất của account hoặc client, giữ chúng vô hiệu hóa đến khi kiểm chứng và đặt lại thông tin cần thiết. Invalidation phiên không thể sửa một mật khẩu hay quyền đã bị quay lùi. Kiểm tra lại endpoint, schema, scopes/client và key inventory phù hợp với binary. Chạy migration nếu cần, vẫn giữ host dừng.
3. Khi restore từ snapshot cũ, dùng gate dưới đây trước khi chạy host. Database đích ở `RESTRICTED_USER`, ingress đóng, maintenance connection là session độc lập. Chế độ này vẫn cho các role SQL có đặc quyền kết nối, vì vậy giữ toàn bộ writer đã dừng và chỉ mở kết nối bảo trì cần thiết. SQL login chạy gate cần quyền đọc schema, cập nhật các bảng và thao tác chế độ truy cập. Ví dụ dùng SQL Server cục bộ qua integrated security. Dùng xác thực/TLS được xác minh theo cấu hình hạ tầng khi kết nối từ xa.

   ```powershell
   $sapiSql = 'localhost'
   $sapiTarget = 'SapiRestoredSynthetic'
   if ($sapiTarget -cnotmatch '^[A-Za-z][A-Za-z0-9_]{0,127}$') { throw 'Invalid database identifier.' }
   sqlcmd -S $sapiSql -E -b -d master -Q "ALTER DATABASE [$sapiTarget] SET RESTRICTED_USER WITH ROLLBACK IMMEDIATE;"
   if ($LASTEXITCODE -ne 0) { throw 'Could not isolate the restored database.' }
   sqlcmd -S $sapiSql -E -I -b -d $sapiTarget -v ExpectedDatabase=$sapiTarget -i ./scripts/Invalidate-RestoredSessions.sql
   if ($LASTEXITCODE -ne 0) { throw 'Session invalidation failed. Keep ingress closed.' }
   ```

   Gate dùng một transaction để tăng account revision, thu hồi browser login, thu hồi mọi family đang mở và tăng generation của mọi đăng ký managed còn trong snapshot, gồm tombstones. Trigger account và family tombstones giữ công việc cleanup trong SQL. Lưu UTC, đích và số lượng từ output ngoài database, gồm `ManagedClientGenerationsAdvanced`. Nếu mất ACK, đối chiếu revision, queue và thời điểm thu hồi trong SQL trước khi tiếp tục. Nếu bất kỳ trạng thái/key bắt buộc nào thiếu hoặc chưa xác minh được, giữ ingress đóng. Nếu phải chọn một backup khác, lặp lại gate trên bản phục hồi mới.
4. Chỉ đưa database về `MULTI_USER` sau khi đối chiếu commit. Khởi động một host trong mạng cô lập, dùng đúng issuer và key ring. Nếu key bị mất/lộ hoặc không thể xác minh, cấu hình khóa ký/mã hóa mới không có overlap cũ và tạo DP ring mới theo incident plan, sau khi cũng áp dụng gate.

   ```powershell
   sqlcmd -S $sapiSql -E -b -d master -Q "ALTER DATABASE [$sapiTarget] SET MULTI_USER;"
   if ($LASTEXITCODE -ne 0) { throw 'Could not enable the reviewed restored database.' }
   dotnet $sapiHost --urls https://localhost:5081
   ```

5. Kiểm tra readiness, đăng nhập mới và đọc dữ liệu đã đối chiếu. Trong diễn tập, kiểm tra access, refresh, authorization code chưa redeem và cookie trước restore đều bị từ chối ngay cả khi cryptographic keys vẫn trùng. So sánh cutoff/revision và đo queue pending. Quan sát cả account và family cleanup hết pending cùng protocol authorization/token bị revoked. Kiểm tra lại database identity, key fingerprints và hồ sơ reconcile trước khi mở ingress. Readiness 200 xác nhận phụ thuộc runtime, còn quyết định cutover cần hồ sơ phục hồi đã hoàn tất.

   ```sql
   SELECT COUNT_BIG(*) AS PendingAccounts, MIN(CreatedAt) AS OldestUtc
     FROM dbo.AccountTokenRevocations WHERE CompletedAt IS NULL;
   SELECT COUNT_BIG(*) AS PendingFamilies, MIN(RevokedAt) AS OldestUtc
     FROM auth.TokenFamilies WHERE RevokedAt IS NOT NULL AND CleanupCompletedAt IS NULL;
   ```

## Tín hiệu và diễn tập

- `/health/live` kiểm tra tiến trình. `/health/ready` kiểm tra schema, SQL ở chế độ ghi và multi-user, trigger thu hồi còn bật, khóa và đăng ký client managed đã cấu hình. SQL error 51045 trong log nghĩa là SQL principal của host thiếu một quyền ghi hiệu lực trên bảng. Cấp các quyền runtime cần cho cập nhật account và hàng đợi thu hồi, CRUD Warehouse, insert/update browser login, token family, OpenIddict authorization và token. Nếu đăng ký administration đã bật, cấp SELECT cho Roles, UserRoles, UserPermissions và RolePermissions. Khi một client có cả hai scope administration, runtime cần thêm INSERT/DELETE Users, INSERT/UPDATE/DELETE Roles, INSERT/DELETE trên ba bảng association và INSERT AdministrationAudit. Probe kiểm tra quyền bằng `HAS_PERMS_BY_NAME` qua chính kết nối runtime và không ghi dữ liệu. Dùng status, timestamp và correlation ID để nối log khi readiness trả 503. Khi mất key ring trong lúc host chạy, đường đăng nhập và authorize trả 503 cho đến khi ring được phục hồi. [Quyền hiệu lực trên SQL Server](https://learn.microsoft.com/en-us/sql/t-sql/functions/has-perms-by-name-transact-sql?view=sql-server-2017)
- Worker xét backlog mỗi 30 giây và cảnh báo tuổi công việc vượt `Operations__CleanupWarningAgeSeconds` (mặc định 300). Trong outage giữ deny đã commit, sửa phụ thuộc và quan sát queue xử lý tiếp. Đối chiếu warning với thông tin commit/retry. Không gọi lại tự động mutation nghiệp vụ có kết quả chưa xác định.
- Cấp quyền đọc sink chỉ cho service/nhóm vận hành phù hợp. Ở ingress, app và log collector không thu raw query, Authorization, Cookie, Set-Cookie, form/body đăng nhập hoặc protocol payload. Lưu số đo của probe cùng điều kiện mạng, tải và môi trường. Kết quả synthetic không xác lập SLA, RTO hay RPO production.

Chạy rehearsal SQL tường minh trên cùng máy với SQL Server dành cho test. Identity SQL và identity chạy test phải đọc/ghi được thư mục dữ liệu được SQL cấu hình. Bài test sinh tên database và backup riêng, tự dọn sau chạy, dùng TestServer cho bước đối chiếu trước gate, không mở cổng mạng.

```powershell
$env:SAPI_SQL_TEST_CONNECTION = 'Server=tcp:localhost,1433;Database=master;Integrated Security=True;Encrypt=True;TrustServerCertificate=True'
dotnet test --project tests/SerenityApi.IntegrationTests/SerenityApi.IntegrationTests.csproj --artifacts-path artifacts/sapi-04a/restore-probe -- --filter-method '*RestoredSnapshotRequiresOfflineInvalidationBeforeReopeningTraffic' --explicit only
```

Sau khi publish, chạy proof tiến trình trên Windows có Node.js, OpenSSL, SQL Server cục bộ qua TCP 1433 và `sqlcmd` dùng Integrated Security. Runner sinh chứng chỉ và dữ liệu riêng, thay tiến trình Kestrel trong khi giữ nguyên HTTPS origin, rồi dọn state thử nghiệm. Giá trị cảnh báo tuổi công việc đặt 1 giây trong rehearsal để thấy warning ở tick 30 giây.

Ca integration kiểm tra quyền ghi tạo một SQL login giới hạn trong database synthetic, thử `DENY` và `GRANT` rồi dọn login. SQL Server thử nghiệm cần cho phép SQL authentication và identity chạy suite cần quyền tạo/xóa login synthetic.

```powershell
node scripts/operations-process-proof.mjs
```

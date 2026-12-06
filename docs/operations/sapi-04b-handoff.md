# Bàn giao baseline SAPI-04B

Hồ sơ SAPI-04B đi cùng nguồn ứng dụng, bản publish và biên nhận kiểm chứng. Đối chiếu full SHA giữa hồ sơ, manifest và checkout trước khi chạy lại. Dùng commit baseline để kiểm tra bản đã bàn giao, và commit candidate trong hồ sơ để tái lập rehearsal. Các lệnh bên dưới dùng PowerShell từ root repository và dữ liệu synthetic. [Phạm vi SAPI-04B](../roadmap/increments.md#sapi-04b--nâng-cấp-và-closeout-baseline) · [Chính sách ghi evidence](../verification/evidence-policy.md)

## Nhận bản publish và kiểm tra contract

1. Lấy bản publish framework-dependent cùng `package-manifest.json` của source SHA được bàn giao. Đối chiếu checksum từng file, digest lock và toolchain theo [runbook một host](sapi-04a-recovery.md#publish-migration-và-start). Khi tự đóng gói từ đúng SHA và cây sạch, dùng `./scripts/Publish-SapiHost.ps1 -OutputDirectory artifacts/sapi-04b-replay` với thư mục đích mới. Giữ hai bản publish baseline/candidate ở hai thư mục riêng.
2. Đối chiếu endpoint với [OpenAPI snapshot](../contracts/api-v1.openapi.json). Xuất snapshot OpenAPI bằng lệnh trong [bootstrap](bootstrap.md#xuất-và-kiểm-tra-contract-sapi-02b), so nội dung và SHA-256 với snapshot, rồi chạy `node scripts/api-contract.mjs check` và `node scripts/sdk-fixture.mjs check`. Nếu có diff, áp dụng quy trình versioning, regeneration và hỗ trợ client cũ theo [hướng dẫn tích hợp](../contracts/client-integration.md#9-sdk-version-và-quy-trình-phát-hành).
3. Chạy suite SQL bằng cấu hình synthetic trong [bootstrap](bootstrap.md#kiểm-thử-với-sql-thật). Ghi riêng kết quả restore/build, test và smoke. Nếu kiểm tra trên source đã merge, đối chiếu Main run theo full SHA và giữ số ca fail, skip, explicit theo từng lượt. [Workflow](../../.github/workflows/bootstrap.yml)

## Chạy Warehouse trên web và CLI .NET

Chuẩn bị Windows, đúng SDK/Node theo manifest, SQL Server local với Integrated Security và `sqlcmd`, Chrome, chứng chỉ HTTPS Development đã được tin cậy, hai cổng loopback 4173 và 4174 còn trống. Chạy lại từ checkout của source cần thử.

```powershell
dotnet restore SerenityApi.slnx --locked-mode
dotnet build SerenityApi.slnx --no-restore
dotnet restore clients/dotnet-probe/SerenityApi.DotnetProbe.csproj --locked-mode
dotnet build clients/dotnet-probe/SerenityApi.DotnetProbe.csproj --no-restore
npm --prefix clients/web-probe ci --ignore-scripts
npm --prefix clients/web-probe test
node scripts/contract-client-proof.mjs --warehouse
node scripts/contract-client-proof.mjs
```

Chỉ tiếp tục sau khi từng lệnh kết thúc thành công. Runner tự tạo database, tài khoản synthetic và host Kestrel. Warehouse proof trên Windows dùng vault DPAPI tạm. Lượt `--warehouse` chạy CRUD, sparse update, quyền writer/reader/denied, đối chiếu Create mất ACK, phiên và logout. Lượt thường chạy đường đọc tương thích trên hai client, callback sai state, refresh và restart. Ghi phiên bản môi trường và kết quả mỗi lượt. [Chi tiết proof](../evidence/SAPI-03B/closeout.md) · [Bootstrap](bootstrap.md#chạy-proof-sapi-03b)

Để thao tác thủ công, dùng host Development theo bootstrap và database synthetic đã có tài khoản thử nghiệm. Đăng nhập bằng PKCE với tài khoản có quyền Warehouse, tạo một Warehouse từ web, đọc và cập nhật chính bản ghi đó qua CLI, tải lại từ web, rồi xóa bản ghi thử. Kiểm tra thêm một tài khoản thiếu quyền nhận `403 / AccessDenied`. Với timeout/mất ACK, đọc và đối chiếu trạng thái đã lưu trước khi cân nhắc gửi lệnh mới. [Web client](../../clients/web-probe/README.md) · [CLI .NET](../../clients/dotnet-probe/README.md)

## Rehearsal với dữ liệu từ phiên bản trước

1. Xác nhận exact version/tag, source SHA, package hash và diff lock của candidate. Xem release notes và các điểm mở rộng đang dùng trong serializer/binding, permission, async handlers/UoW, token validation, store, clock/leeway/cache và migration. So hai đường migration độc lập. Nếu EF dùng cùng schema, chạy `dotnet tool restore` rồi `dotnet ef migrations has-pending-model-changes --context AuthDbContext --project src/SerenityApi.Web --no-build` từ bản đã build. Ghi migration bắt buộc, tương thích hai chiều và điều kiện dừng trước cutover. [Chiến lược nâng cấp](deployment-and-upgrades.md#11-chiến-lược-nâng-cấp)
2. Dùng binary cũ tạo schema, users/permissions, một Warehouse và hai family có trạng thái khác nhau. Giữ một phiên còn hạn và thực hiện revoke phiên còn lại trước cutover. Ghi metadata phiên, deadline, schema history `dbo.VersionInfo` và `auth.__EFMigrationsHistory`, issuer và fingerprint công khai của khóa. Sao lưu SQL bằng checksum ở watermark đã ghi và giữ độc lập các security events sau watermark. [Backup nhất quán](sapi-04a-recovery.md#backup-nhất-quán)
3. Đóng ingress, dừng host cũ rồi chạy migration của candidate trên dữ liệu đã có, dùng identity migration riêng. Giữ nguyên issuer, signing/encryption credentials và DP key ring/application name. Đưa candidate lên bằng identity runtime, kiểm tra readiness và đối chiếu hai bảng migration history. Khi migration/readiness sai hoặc có thay đổi schema ngoài dự kiến, giữ ingress đóng để chẩn đoán.
4. Qua candidate, kiểm tra access còn hạn, access đã revoke, rotation refresh/phiên revoke, thời hạn tuyệt đối, cookie còn hạn, CSRF, schema payload và Warehouse CRUD. Đọc lại Warehouse tạo trước cutover. Bằng chứng trước và sau cutover cần dùng cùng trạng thái được tạo bởi binary cũ. Chạy thêm SDK và client smoke trên candidate với database synthetic riêng theo mục trên. Lưu kết quả rollback, schema history, hash artifact và provenance theo [ma trận nghiệm thu](../verification/acceptance-matrix.md).

### Tái lập từ đúng bản đã kiểm chứng

Tải hai ZIP, EF Down và biên nhận từ bản phát hành evidence có version. Tệp manifest trong repo ghi URL, số byte và SHA-256 cho từng asset. Hai ZIP giữ nguyên `publish/` và `package-manifest.json` của lượt kiểm chứng, kèm giấy phép trong `licenses/`. Chạy từ checkout của PR SAPI-04B có hai truy vấn SQL snapshot. Lượt chạy cần Windows, SQL Server loopback, OpenSSL và các tiền điều kiện ở trên. [Artifact manifest](../evidence/SAPI-04B/artifact-manifest.json)

```powershell
$record = Get-Content docs/evidence/SAPI-04B/artifact-manifest.json -Raw | ConvertFrom-Json
$replay = 'artifacts/sapi-04b/replay-v1'
gh release download $record.publication.tag --repo chung6a8m/serenity-api --dir $replay
if ($LASTEXITCODE) { throw 'Evidence download failed.' }

foreach ($asset in $record.publication.assets) {
    $file = Get-Item -LiteralPath (Join-Path $replay $asset.name)
    if ($file.Length -ne $asset.bytes -or (Get-FileHash -LiteralPath $file.FullName).Hash -ne $asset.sha256) {
        throw "Release asset checksum differs: $($asset.name)"
    }
}
foreach ($role in 'baseline', 'candidate') {
    $bundle = $record.$role
    $destination = Join-Path $replay $role
    Expand-Archive -LiteralPath (Join-Path $replay $bundle.archive) -DestinationPath $destination
    $manifestFile = Join-Path $destination $bundle.fullManifest
    if ((Get-FileHash -LiteralPath $manifestFile).Hash -ne $bundle.fullManifestSha256) {
        throw "Package manifest checksum differs: $role"
    }
    $manifest = Get-Content -LiteralPath $manifestFile -Raw | ConvertFrom-Json
    $publish = (Resolve-Path (Join-Path $destination 'publish')).Path
    $paths = @(Get-ChildItem -LiteralPath $publish -Recurse -File | ForEach-Object {
        [IO.Path]::GetRelativePath($publish, $_.FullName).Replace('\', '/')
    })
    if ($manifest.source -ne $bundle.source -or $manifest.files.Count -ne $bundle.publishedPathsVerified -or
        (Compare-Object $manifest.files.path $paths -CaseSensitive)) {
        throw "Source or publish path inventory differs: $role"
    }
    foreach ($entry in $manifest.files) {
        if ((Get-FileHash -LiteralPath (Join-Path $publish $entry.path)).Hash -ne $entry.sha256) {
            throw "Published file checksum differs: $($entry.path)"
        }
    }
}

node scripts/operations-process-proof.mjs `
  "$replay/baseline/publish/SerenityApi.Web.dll" `
  "$replay/candidate/publish/SerenityApi.Web.dll" `
  "$replay/candidate-down.sql" `
  "$replay/process-snapshots-replay.json"
if ($LASTEXITCODE) { throw 'Upgrade rehearsal failed.' }
```

Lượt tái lập sinh database, khóa và ID synthetic mới. Đối chiếu SHA của input và các bất biến trong từng lượt. `baseline.schema` bằng `afterRollback.schema`, `beforeUpgrade.state` bằng `afterUpgrade.state`, và `beforeRollback.state` bằng `afterRollback.state`. Runner ghi các mã HTTP quan sát, kết quả cleanup và SHA-256 của hai DLL, SQL Down và mã snapshot. Các ID trong snapshot là digest và chỉ đối chiếu giữa các checkpoint của cùng lượt chạy.

Khi muốn tự build để kiểm tra candidate khác, xuất SQL Down từ checkout candidate đã build bằng cấu hình Development proof và SQL synthetic như bootstrap.

```powershell
dotnet ef migrations script OpenIddict8Preview AccountSessionRevision --project src/SerenityApi.Web --context AuthDbContext -o artifacts/sapi-04b/candidate-down.sql
```

## Rollback package, schema và khóa

- **Schema và dữ liệu tương thích với bản cũ.** Giữ ingress đóng và dừng candidate. Chạy lại bản publish baseline đã xác minh hash trên database hiện tại, với issuer và kho khóa tương thích. Kiểm tra readiness, hai migration histories, Warehouse, access/refresh còn hiệu lực và một phiên đã revoke trong thời gian candidate chạy trước khi mở traffic. Giữ các revocations và dữ liệu mới đã commit. Nếu binary cũ không đọc được state/token do candidate tạo, xử lý theo kế hoạch chuyển phiên đã kiểm chứng hoặc tiếp tục giữ ingress đóng.
- **Schema hoặc dữ liệu không tương thích.** Dùng bước rollback migration đã diễn tập và xác nhận bảo toàn dữ liệu, hoặc khôi phục bản backup thành một database riêng. Trước khi mở SQL đích cho runtime, reconcile các thay đổi account, quyền, mật khẩu, client và nghiệp vụ sau watermark, rồi áp dụng offline invalidation. Xác nhận token/cookie/code cũ bị từ chối, đăng nhập mới chạy được, queue cleanup xử lý xong và dữ liệu đúng trước cutover. [Restore và invalidation](sapi-04a-recovery.md#restore-từ-snapshot-cũ)
- **Credentials.** Duy trì signing/encryption overlap và certificate bọc DP ring theo cửa sổ hiệu lực đã kiểm chứng. Dùng lại khóa cũ chỉ khi chúng còn hợp lệ trong policy hiện tại. Khi mất/lộ khóa, áp dụng incident plan, invalidation và đăng nhập lại trước khi mở traffic. [Restart và thay khóa](sapi-04a-recovery.md#restart-và-thay-khóa-định-kỳ)

## Nâng cấp audit quyền quản trị

Chạy business migration `20261205210000` trước khi bật binary SAPI-07F. Migration thêm cột nullable `dbo.AdministrationAudit.PermissionDelta` kiểu `nvarchar(max)`. Audit cũ giữ nguyên và có delta NULL. SQL kiểm JSON array và giới hạn 2.700.000 byte. Một thay thế toàn tập từ 1.000 key cũ sang 1.000 key mới ghi tối đa 2.000 delta. Cột giới hạn kích thước ở database mà vẫn giữ đủ các key Unicode khi JSON escape.

Kiểm tra readiness sau migration bằng runtime principal có quyền INSERT audit. Host kiểm metadata cột bằng quyền hiện có. Audit giữ cùng transaction với permission state, Version và PermissionGeneration. Kiểm tra lỗi audit bằng fixture SQL synthetic. [Hồ sơ SAPI-07F](../evidence/SAPI-07F/closeout.md)

Khi cần rollback binary, giữ cột mới và audit đã commit. SQL INSERT của binary trước với danh sách cột cũ vẫn hợp lệ sau migration. Down migration từ chối xóa dữ liệu audit. Diễn tập khởi động lại binary cũ trên topology đích theo hướng dẫn rollback ở trên.

## Backlog kỹ thuật

Hai ca Native E2E lỗi chuyển tiếp đã có bằng chứng `LOCAL_VERIFIED` trên laptop. SAPI-05B kiểm HTTP 503 từ Kestrel khi SQL offline. Lượt sau SAPI-07 kiểm mất ACK refresh sau commit bằng Kestrel, SQL và DPAPI. [05B](../evidence/SAPI-05B/closeout.md) · [Proof Native mất ACK](../evidence/native-refresh-lost-ack/closeout.md)

| Hạng mục | Bằng chứng cần bổ sung | Thời điểm |
| --- | --- | --- |
| Ingress tại topology đích | Một-hop ingress và quota hai nguồn đã đạt `LOCAL_VERIFIED` trên laptop. Kiểm lại forwarded trust, host allowlist, TLS và quota ở topology đích. [Closeout ingress](../evidence/ingress-login-quota/closeout.md) · [Hướng dẫn ingress](deployment-and-upgrades.md#5-https-proxy-và-ranh-giới-webapi) | Trước khi mở login qua ingress |
| Khả năng phục hồi tại đích | Diễn tập backup/restore tại topology thật, đo RTO/RPO, xác minh retention, ACL kho khóa và log sink, telemetry và tải. Khi dùng nhiều instance, kiểm tra key ring dùng chung, khóa migration, invalidation và worker. [Giới hạn SAPI-04A](../evidence/SAPI-04A/closeout.md#giới-hạn-và-bàn-giao) | Khi đã chọn hạ tầng đích |
| Mở rộng surface và mutation | Nếu mở file/export, kiểm tra quyền bản ghi, retention, cleanup và endpoint inventory. Nếu cần retry lệnh ghi, định nghĩa idempotency/outcome contract cùng proof SQL cho duplicate, mất ACK và race. [Hợp đồng API](../contracts/api-contract.md) | Theo increment chức năng được giao |

Đọc trạng thái upgrade và `ACC-MUTATION-005` trực tiếp ở ma trận nghiệm thu khi xét baseline closeout. Phạm vi production gồm cấu hình đích và quyết định của chủ dự án theo [owner decisions](../decisions/owner-decisions.md).

# SAPI-07 — API quản trị và SDK

Các dòng ghi phần đã kiểm chứng local và giới hạn đã biết. Hồ sơ increment liên kết giữ SHA nguồn, lệnh, môi trường và kết quả. [Ma trận](../../verification/managed-clients-and-administration-acceptance.md) · [Closeout toàn chuỗi](../SAPI-05-07/closeout.md)

| ID | Bằng chứng local và ranh giới |
| --- | --- |
| ACC-ADMIN-001 | Fresh SQL, bootstrap offline, repeat và readiness. 07E kiểm quyền SQL hiệu lực. [07A](../SAPI-07A/closeout.md) |
| ACC-ADMIN-002 | Native admin-only PKCE/refresh, /me và Warehouse denial. 07E dùng đăng ký Web và Native riêng. [07A](../SAPI-07A/closeout.md) |
| ACC-ADMIN-003 | Safe DTO và strict fields, từ chối projection/sort credential. [07A](../SAPI-07A/closeout.md) |
| ACC-ADMIN-004 | Association 1001 trả 409. Hai SDK round-trip trọn tập 1000 tại 07C–07D. [07A](../SAPI-07A/closeout.md) |
| ACC-ADMIN-005 | Catalog, stored grants và retired keys. 07D đọc và bỏ retired key. [07A](../SAPI-07A/closeout.md) |
| ACC-ADMIN-006 | Version backfill và rehash giữ SecurityRevision. 07E kiểm đúng binary baseline. [07A](../SAPI-07A/closeout.md) |
| ACC-ADMIN-007 | Grant tiers và target inactive có quyền nhạy cảm. [07A](../SAPI-07A/closeout.md) |
| ACC-USER-001 | CRUD, login và username policy. Chưa có lượt username-equivalence race riêng cho admin Create. [07B](../SAPI-07B/closeout.md) |
| ACC-USER-002 | Sparse update, từ chối Roles, Version cũ và Version mới. 07E kiểm Email:null trên wire. [07B](../SAPI-07B/closeout.md) |
| ACC-USER-003 | Modern hash, Credentials, writeOnly schema và .NET DTO diagnostics. [07B](../SAPI-07B/closeout.md) |
| ACC-USER-004 | SQL rollback khi audit INSERT lỗi và thu hồi access/refresh/code/cookie. [07B](../SAPI-07B/closeout.md) |
| ACC-USER-005 | Reserved name, self-disable và concurrent root deactivation. [07B](../SAPI-07B/closeout.md) |
| ACC-USER-006 | User Delete và cleanup qua hai SDK trong 07E. Chưa có lượt riêng với business FK synthetic. Inventory không có Undelete. [07B](../SAPI-07B/closeout.md) |
| ACC-USER-007 | Target/Credentials policy và concurrent root mất quyền khi đến lượt ghi. Chưa có barrier riêng khi demote delegated actor. [07B](../SAPI-07B/closeout.md) |
| ACC-ROLE-001 | CRUD, tên trùng, IDs int32 và Version. Unique index chuẩn hóa vào schema tại 07A. [07C](../SAPI-07C/closeout.md) |
| ACC-ROLE-002 | Replace, stale, clear và round-trip 1000 IDs qua hai SDK. 07B kiểm từ chối Entity.Roles. [07C](../SAPI-07C/closeout.md) |
| ACC-ROLE-003 | Virtual implied grants khi rename và policy membership. Chưa có barrier riêng cho đổi role grant hoặc demote actor khi mutation đang chờ. [07C](../SAPI-07C/closeout.md) |
| ACC-ROLE-004 | RoleInUse và assign/delete race không để orphan. [07C](../SAPI-07C/closeout.md) |
| ACC-PERM-001 | Reject malformed/duplicate và retired adds. Hai SDK round-trip cả full set 1000 Unicode keys. [07D](../SAPI-07D/closeout.md) |
| ACC-PERM-002 | Precedence và implication một cấp theo evaluator pin. [07D](../SAPI-07D/closeout.md) |
| ACC-PERM-003 | Target inactive, isolated principal và A/B/A. [07D](../SAPI-07D/closeout.md) |
| ACC-PERM-004 | Role grant, direct deny và inherit đổi /me và Warehouse với cùng bearer. [07D](../SAPI-07D/closeout.md) |
| ACC-PERM-005 | Full-set grant guard, retired adds và tiers 07A. [07D](../SAPI-07D/closeout.md) |
| ACC-PERM-006 | SQL rollback giữa DELETE và INSERT, một editor commit và editor còn lại nhận 409. [07D](../SAPI-07D/closeout.md) |
| ACC-ASDK-001 | Hai consumer độc lập chạy /me, User/Role CRUD, membership, grant/deny/inherit, 403 và revoke đổi thành 401. Chrome thực hiện PKCE theo đăng ký Web/Native. Node và .NET chạy SDK đóng gói; auth adapter có proof riêng ở 05B. [07E](#sdk-đóng-gói-và-vận-hành) |
| ACC-ASDK-002 | Hai archive local và hai consumer build ngoài cây nguồn. Kiểm optional/null, int32 và Version. SHA-256 bên dưới. [07E](#sdk-đóng-gói-và-vận-hành) |
| ACC-ASDK-003 | User Update, UserRole Update và SetPassword gửi một lần sau mất ACK. SQL kiểm đúng số commit. TypeScript dùng Kestrel, .NET fault fixture dùng TestServer + SQL thật. Chưa diễn tập 429 qua rate limiter trên topology đích. [07E](#sdk-đóng-gói-và-vận-hành) |
| ACC-EXTOPS-001 | Upgrade từ baseline pin giữ dữ liệu và official ID, backfill Versions và thu hồi family chưa bind. Fresh bootstrap theo 07A. Restore giữ tombstone và tăng generation. Chưa diễn tập downgrade binary trên topology đích. [07E](#sdk-đóng-gói-và-vận-hành) |
| ACC-EXTOPS-002 | OpenAPI 1.7 byte-match và inventory 30 operations. Warehouse regression qua Chrome và .NET/DPAPI. SOURCE_REVIEWED xác nhận 0 patch Serenity core. [07E](#sdk-đóng-gói-và-vận-hành) |
| ACC-EXTOPS-003 | Closeout gốc: đối chiếu 46 ID, giới hạn từng proof và CI NOT_VERIFIED. [07E](#sdk-đóng-gói-và-vận-hành). Bổ sung: PR #32 và Main CI #47545388352 tại `74ac9e67` đạt regression CI_VERIFIED; kết quả từng proof local giữ nguyên. [CI recovery](../SAPI-05-07/ci-recovery.md) |

## SDK đóng gói và vận hành

Source `e33ffca1a916ac3cff453cbe879fd18dc6098ffe` trên Windows x64 10.0.26300, .NET SDK 10.0.404, runtime 10.0.15, Node 26.13.1, Chrome 158.0.8127.108, SQL Server 14.0.2150.2 với Integrated Security. Upgrade dùng binary build từ `d6777f65fff3ae0509e074bcf70928e5affda572` và SQL synthetic.

Review độc lập phát hiện kiểm tra quyền SQL chưa đủ cho admin. Test RED quan sát readiness 200 khi deny INSERT audit. Lượt GREEN nhận 503 và phục hồi 200 sau khi cấp lại. Hai consumer đã chạy lại qua các đăng ký Web và Native riêng sau khi sửa.

| Artifact | SHA-256 của lượt local |
| --- | --- |
| [OpenAPI 1.7.0](../../contracts/api-v1.openapi.json) | `751378bbdd02d8f25782a43241ba5bc274cf92e8122b9f06bedabca1bcf98297` |
| `serenity-api-sdk-1.7.0.tgz` | `71ecbfc412d9d6c4d3209d83051be4034d5524db1c235596872384220a992760` |
| `SerenityApi.Sdk.1.7.0.nupkg` | `a0d1052f07abb2d9b63ffda951f5870b4d44e7ae295244ed4a047afc8e3f5813` |

```powershell
dotnet tool restore
dotnet restore SerenityApi.slnx --locked-mode
dotnet build SerenityApi.slnx --no-restore
dotnet test --project tests/SerenityApi.IntegrationTests/SerenityApi.IntegrationTests.csproj --no-restore --no-build
dotnet test --project tests/SerenityApi.IntegrationTests/SerenityApi.IntegrationTests.csproj --no-restore --no-build -- --filter-method '*RestoredSnapshotRequiresOfflineInvalidationBeforeReopeningTraffic' --explicit only
dotnet test --project tests/SerenityApi.SdkTests/SerenityApi.SdkTests.csproj --no-restore --no-build
npm --prefix clients/typescript-sdk test
npm --prefix clients/web-probe test
node --test scripts/api-contract.test.mjs
dotnet src/SerenityApi.Web/bin/Debug/net10.0/SerenityApi.Web.dll --export-openapi artifacts/sapi-07e-host.openapi.json --environment Development --Authentication:EnableProofClient=true
node scripts/api-contract.mjs check
node scripts/sdk-fixture.mjs check
node scripts/contract-client-proof.mjs --warehouse
node scripts/administration-client-proof.mjs (Join-Path $env:TEMP 'sapi-00b-playwright/node_modules/playwright-core')
```

Suite tích hợp 240 PASS, 0 FAIL. Một test restore explicit được lọc khỏi lượt mặc định và PASS khi chạy riêng. SDK .NET 30/30, TypeScript 23/23, web probe 4/4, contract tooling 6/6. Hai archive cài đặt cục bộ từ thư mục tạm.

[Consumer examples](../../../clients/administration-examples/README.md) · [Hợp đồng quản trị](../../contracts/administration-api.md) · [Khôi phục host](../../operations/sapi-04a-recovery.md#restore-từ-snapshot-cũ)

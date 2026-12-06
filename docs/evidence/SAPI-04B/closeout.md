# SAPI-04B — Nâng cấp và bàn giao baseline

[Phạm vi](../../roadmap/increments.md#sapi-04b--nâng-cấp-và-closeout-baseline) · [Bàn giao và tái lập](../../operations/sapi-04b-handoff.md) · [Kiểm kê, source và artifact manifests](inventory.md)

**CLOSED — 05/12/2026 (Asia/Bangkok)** sau [PR #14](https://github.com/chung6a8m/serenity-api/pull/14) merge vào Main `72c6fe602227439c97ca7d156823b28f1a5d0d17`. Rehearsal/rollback/mutation Windows giữ **PASS · LOCAL_VERIFIED**; suite Main sau merge là **CI_VERIFIED** (không protected). [Milestone SAPI-04](../SAPI-04/closeout.md) · [Toàn baseline SAPI-00–04](../SAPI-00-04/closeout.md).

## Main CI sau merge và review disposition

- [Push workflow #47477817573](https://github.com/chung6a8m/serenity-api/actions/runs/47477817573) tại đúng Main HEAD `72c6fe602227439c97ca7d156823b28f1a5d0d17`, job `145541350176`: **success**. Đã đọc raw job log; SQL/TestServer **197 PASS, 0 fail, 1 explicit skipped** (restore explicit được chạy **1/1 PASS local**), .NET SDK **19/19**, TypeScript **20/20**, web **3/3**, contract tooling **6/6**; build **0 warning, 0 error**, OpenAPI 1.2.0 khớp snapshot từng byte.
- [`sapi-bootstrap`](https://github.com/chung6a8m/serenity-api/actions/runs/47477817573/artifacts/15914916795): GitHub artifact ID `15914916795`, SHA-256 metadata `bc2f8993555c977faf164410a6a48e4b2dde7ac7a734c76c0deee621955cc290`, hết hạn `2026-12-19T04:20:30Z`. [`sapi-host`](https://github.com/chung6a8m/serenity-api/actions/runs/47477817573/artifacts/15914566774): ID `15914566774`, SHA-256 metadata `70362e9a13f85be4179a62d9bd1074a25bd576d36540f41a4e4e25beb118e3bb`, hết hạn `2026-12-19T04:20:32Z`. Những digest này do GitHub công bố; chưa tải và hash lại archive trong lượt closeout.
- Review vòng hai của PR #14 xác nhận P1 (asset accessibility) và P2 (schema/state rollback oracle) đã được sửa trên HEAD PR `74090fcc4c1eec7162720dc13c71796e40444de5`. Cả hai review threads đã được resolved. Kiểm tra release cho thấy **9 assets** với size/SHA metadata phù hợp [manifest](artifact-manifest.json). Review không đồng nghĩa tái chạy local Kestrel/SQL ở người thực hiện closeout này.

## Source và môi trường

| Vai trò | Source và artifact |
| --- | --- |
| Baseline triển khai | [56dd089313f0ae54e5f3b3bfa26fd6ab4b0820b3](https://github.com/chung6a8m/serenity-api/commit/56dd089313f0ae54e5f3b3bfa26fd6ab4b0820b3), bản publish baseline, Serenity 10.12.0 và OpenIddict 7.10.1. [Main CI SAPI-04A](https://github.com/chung6a8m/serenity-api/actions/runs/47458688140) |
| Runner kiểm chứng bàn giao | Lượt đầu dùng `a93d526a50841ff38dd0e33ee70576555e0d2a21`. Lượt sau review dùng `477569a20668e9d3e3b93938ddac12cd9a8d907c`. Snapshot ghi SHA-256 của runner và hai truy vấn schema/state. Hai gói ứng dụng giữ source như trên. |
| Candidate diễn tập | [4ea0a9e61c675b39f42d282bd39e6fb0cc6608e6](https://github.com/chung6a8m/serenity-api/commit/4ea0a9e61c675b39f42d282bd39e6fb0cc6608e6), nhánh `codex/sapi-04b-rehearsal`. OpenIddict `8.0.0-preview.8.3250`. [Diff rehearsal](https://github.com/chung6a8m/serenity-api/compare/56dd089313f0ae54e5f3b3bfa26fd6ab4b0820b3...4ea0a9e61c675b39f42d282bd39e6fb0cc6608e6) |

Lượt chạy local ngày 05/12/2026 (Asia/Bangkok) dùng Windows x64 10.0.26300, .NET SDK 10.0.404, ASP.NET Core 10.0.15, Node 26.13.1, Chrome 158.0.8127.108, SQL Server Developer 14.0.2150.2 và Integrated Security trên loopback. Mỗi runner tạo và dọn database synthetic riêng. TestServer và smoke hai client dùng Development proof profile. Process rehearsal dùng profile managed, một HTTPS issuer loopback và cùng SQL, signing/encryption keys, khóa bọc DP và cookie key ring trong cả hai lần đổi binary.

## ACC-UPGRADE-001 — Package và source diff

NuGet công bố Serenity 10.12.0 và OpenIddict 7.10.1 là bản ổn định mới nhất của các package đang dùng vào ngày kiểm tra. Lượt diễn tập chọn preview upstream đã phát hành ngày 03/12/2026. Bốn package trực tiếp khóa vào cùng version, cùng commit nguồn `298c8423d26ad80c34d5fdb56cb9d8d554bee391` và Apache-2.0. EF Core 10.0.15 và IdentityModel 8.23.0 giữ cùng version. Lock candidate resolve thêm dependency hosting cho pruning mặc định. [Release preview](https://github.com/openiddict/openiddict-core/releases/tag/8.0.0-preview.8) · [Diff upstream](https://github.com/openiddict/openiddict-core/compare/101aeb482264eed64c1b4b34bf8be11a50ff826b..298c8423d26ad80c34d5fdb56cb9d8d554bee391) · [NuGet](https://www.nuget.org/packages/OpenIddict.Server.AspNetCore/8.0.0-preview.8.3250)

- Candidate thêm stores Resources và Sessions, FK token → session và thu hẹp ID/FK của store từ 450 xuống 100 UTF-16 code units. Migration kiểm tra độ dài trước khi đổi schema, dựng lại PK/FK, giữ các bảng business và auth family của ứng dụng. SQL Down phục hồi kích thước ID cũ và xóa các đối tượng riêng của preview.
- Candidate thêm pruning nền cho authorization, session và token. Cấu hình candidate tắt ba pruning đó để giữ semantics vận hành hiện hành. Một số token handlers upstream chuyển sang singleton và lấy manager theo scope xử lý. Các anchor handler của ứng dụng giữ được. Clock skew bằng 0, refresh reuse leeway bằng null và entity caching tắt theo cấu hình ứng dụng. Default reuse upstream vẫn là 30 giây. Optional session-entry validation của thư viện dùng session ID upstream khi được bật. TokenFamily tiếp tục thực thi lifecycle của ứng dụng.
- Serializer HTTP, Serenity async handlers và client SDK dùng cùng package/source. Hai host publish xuất OpenAPI 1.2.0 khớp từng byte với snapshot, SHA-256 `375d92e7da0bde65774326110dc4f8ac32535d449e2f74a94b879251cc2f8b9d`. Cả hai locked restore, build và publish đạt. Inventory xác minh 0 patch Serenity core và so các DLL upstream đã publish với archive đã khóa. [Kiểm kê](inventory.md)

## ACC-UPGRADE-002 — Cutover và rollback trên dữ liệu cũ

1. Host 7.10.1 migrate và seed Warehouse cùng tài khoản. Trước cutover, tạo một family còn hạn và một family đã bị thu hồi với việc cleanup đang chờ do SQL từ chối cập nhật.
2. Dừng Kestrel, migrate offline bằng candidate rồi mở lại cùng HTTPS issuer. Cookie, bearer, refresh và thời hạn tuyệt đối của family còn hạn được giữ. Family đã thu hồi vẫn bị chặn. Worker candidate tiếp tục việc đã ghi bền vững và hoàn thành cleanup sau khi SQL khả dụng.
3. Dừng candidate. Áp dụng EF Down vào cùng database và đối chiếu định nghĩa catalog với schema baseline. So metadata cột, ánh xạ cột FK và bảng đích, hành vi DELETE/UPDATE, trạng thái enabled/trusted, khóa PK/UQ, index key order/direction/INCLUDE/filter, default/check và lịch sử migration. Đối chiếu SHA-256 ID, quan hệ, status, thời hạn và số lượng authorization/token/family trước và sau Down khi cả hai host đều đã dừng. Bản baseline khởi động lại, đọc đúng Warehouse cũ, chấp nhận và xoay token do candidate cấp cùng family, giữ deadline và tiếp tục từ chối family đã revoke. Key rollover kiểm tra overlap và loại độc lập khóa ký/mã hóa trong bước sau rollback.
4. Chạy cùng runner với hai package giống version bị từ chối. Lượt rehearsal đầu tiên dừng ở rollback khi sqlcmd nhận BOM do EF ghi. Bỏ BOM tại biên stdin và chạy lại toàn bộ trên database mới. Hai lượt hoàn chỉnh qua bảy tiến trình Kestrel, gồm một lượt do reviewer chạy độc lập. [Process receipt](receipts/upgrade-process.txt) · [Replay của reviewer](receipts/upgrade-process-independent.txt)

Sau review, runner mới chạy lại với đúng hai gói ban đầu và EF Down. Snapshot schema baseline và sau Down khớp. Cả 4 authorizations, 16 tokens và 4 families ở lượt chạy chính giữ cùng state trước và sau Down. Hai probe trên SQL thật đều bị từ chối theo kỳ vọng. Probe thứ nhất thay thứ tự key columns của index và giữ cùng tên. Probe thứ hai thay refresh generation của các family sau Down. Runner ghi lần lượt sai khác ở `indexColumns` và `families`. [Snapshot chính](https://github.com/chung6a8m/serenity-api/releases/download/sapi-04b-evidence-v1/process-snapshots.json) · [Biên nhận probe](https://github.com/chung6a8m/serenity-api/releases/download/sapi-04b-evidence-v1/oracle-negative-probes.txt)

Bản candidate chạy suite SQL/TestServer, gồm CSRF âm, refresh/revoke, expiry, contract, cache isolation và CRUD. Hai client chạy Warehouse smoke trên Chrome/DPAPI và SQL thật tại candidate `aaabf2ddf4f9f41d3c00b1fb5b6acf105acca053`. Các commit candidate sau lượt này sửa cách runner đọc BOM của EF Down và mở rộng danh sách bảng kỳ vọng để giữ kiểm tra inventory chính xác với schema preview. Diff ứng dụng, lock và client rỗng. Kiểm kê OpenAPI/SDK dùng cùng contract và mã client của baseline.

## ACC-MUTATION-005 — Oracle phạm vi bản ghi

Chạy `PrivateRecordsHaveTheSameScopeAcrossReadsAndWrites` trên SQL thật tại runner source đã ghi. Bản gốc đạt 1/1. Lượt tạm bỏ điều kiện phạm vi ở Warehouse List làm ca thất bại tại `Assert.Empty()` vì kết quả có bản ghi của chủ khác. Khôi phục tệp byte-for-byte, build lại và ca đạt 1/1. Mutant chỉ tồn tại trong local checkout lúc chạy. Asset công khai gồm test receipt và dấu vân tay SHA-256 của diff cục bộ. Nhánh CSRF có ca regression âm trong suite thông thường. [Biên nhận ba lượt](receipts/mutation-summary.txt)

## Lệnh và kết quả

Chạy các lệnh tương ứng từ checkout đúng commit. Lệnh publish, EF Down, export OpenAPI, client và process proof đầy đủ ở [runbook](../../operations/sapi-04b-handoff.md).

```powershell
dotnet restore SerenityApi.slnx --locked-mode
dotnet build SerenityApi.slnx --no-restore
$env:SAPI_SQL_TEST_CONNECTION = 'Server=tcp:localhost,1433;Database=master;Integrated Security=True;Encrypt=True;TrustServerCertificate=True'
dotnet test --project tests/SerenityApi.IntegrationTests/SerenityApi.IntegrationTests.csproj --no-restore --no-build
dotnet test --project tests/SerenityApi.IntegrationTests/SerenityApi.IntegrationTests.csproj --no-restore --no-build -- --filter-method '*RestoredSnapshotRequiresOfflineInvalidationBeforeReopeningTraffic' --explicit only
dotnet test --project tests/SerenityApi.IntegrationTests/SerenityApi.IntegrationTests.csproj --no-restore --no-build -- --filter-method '*PrivateRecordsHaveTheSameScopeAcrossReadsAndWrites'
dotnet test --project tests/SerenityApi.SdkTests/SerenityApi.SdkTests.csproj --no-restore --no-build
npm --prefix clients/typescript-sdk test
npm --prefix clients/web-probe test
node --test scripts/api-contract.test.mjs
node scripts/api-contract.mjs check
node scripts/sdk-fixture.mjs check
node scripts/contract-client-proof.mjs --warehouse
```

| Kiểm chứng | Baseline | Candidate |
| --- | --- | --- |
| Locked restore, build, publish | PASS, 0 lỗi, 0 warning build | PASS, 0 lỗi, 0 warning build |
| Suite SQL/TestServer | 197 PASS, 0 fail, 1 explicit tách riêng | 197 PASS, 0 fail, 1 explicit tách riêng |
| Restore SQL explicit | 1/1 PASS trên source triển khai | 1/1 PASS |
| Warehouse web và CLI .NET | PASS, gồm SQL đối chiếu write/rotation | PASS, gồm SQL đối chiếu write/rotation |
| SDK và công cụ dùng chung | .NET 19/19, TypeScript 20/20, web 3/3, contract tooling 6/6 | Cùng source, lock và wire contract |
| OpenAPI xuất từ package | Khớp snapshot 1.2.0 | Khớp snapshot 1.2.0 |

Candidate chạy thêm `-c Release` cho build và hai lượt SQL cuối. Hồ sơ local đầy đủ ở `artifacts/sapi-04b/`. SQL Down có SHA-256 `33213f77f6dbfa245ad0c4641cb0f5d5ffff04722b92a423dc7ccc75278bd95e`. Receipt gốc qua hai lượt process có SHA-256 lần lượt `c7424c996f5acba94557025f0281fb77f5af5d209e2315a82dc3120a0a9a761a` và `941f0303545d82feb7d11e0776b6d5228cf09949a85fde16448794a8056ef1d7`. [Artifact manifest](artifact-manifest.json)

## ACC-UPGRADE-003 — Review và giới hạn

Sub-agent kiểm tra source, đối chiếu SHA-256 từng tệp của cả hai ZIP rồi chạy lại process proof từ hai ZIP đã giải nén. Cả hai lượt với oracle mới qua bảy tiến trình Kestrel. GitHub Release evidence v1 cung cấp đúng hai ZIP, manifest nguyên bản ở gốc mỗi ZIP, SQL Down, các snapshot đã lọc và biên nhận mutation. Đã tải lại từ URL công khai, đối chiếu kích thước và SHA-256. Tệp được lưu theo vòng đời của release. [Evidence v1](https://github.com/chung6a8m/serenity-api/releases/tag/sapi-04b-evidence-v1) · [Snapshot lượt độc lập](https://github.com/chung6a8m/serenity-api/releases/download/sapi-04b-evidence-v1/process-snapshots-independent.json) · [Manifest và checksum](artifact-manifest.json)

SQL snapshot chỉ xuất các trường trong allowlist. Dữ liệu gồm schema catalog, digest của ID tổng hợp và lifecycle metadata. Runner kiểm tra marker của credential trước khi ghi kết quả. Hạn chế lưu trữ của bộ bằng chứng gồm snapshot chọn lọc thay cho dump SQL và PDB gốc có đường dẫn build. Hồ sơ bàn giao cung cấp lệnh tái lập độc lập cho Warehouse web/.NET, kiểm checksum, các bước dừng ingress, rollback và reconciliation. Các hồ sơ 00–04A được dẫn qua [roadmap](../../roadmap/README.md).

Candidate OpenIddict 8 chỉ dùng để diễn tập. Bản baseline bàn giao dùng pin 7.10.1. Rollback đã chạy trên dữ liệu synthetic và các family đang dùng trong ứng dụng. EF Down loại bỏ các đối tượng preview, vì vậy cần kế hoạch dữ liệu riêng nếu triển khai các tính năng mới dựa vào Resources/Sessions. Hai giới hạn native CLI với HTTP 503 SQL/Kestrel và mất ACK refresh SQL/Kestrel của SAPI-03 tiếp tục theo backlog. Nghiệm thu production cần bằng chứng theo topology, recovery, ingress và retention tại đích. [Backlog bàn giao](../../operations/sapi-04b-handoff.md#backlog-kỹ-thuật)

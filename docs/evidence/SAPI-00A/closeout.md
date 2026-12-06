# Closeout SAPI-00A

- Trạng thái **CLOSED** (proof local và Main CI), cho [card SAPI-00A](../../roadmap/increments.md#sapi-00a--baseline-có-thể-tái-lập). Nhánh `codex/sapi-00a`, source chạy trên clone sạch `28bf74fca7a8b1c2351358bcdce6f607a53f4b4e`.
- Phiên chạy ngày 04/12/2026 lúc 16:26 ICT, Windows x64 build 26300, SDK .NET `10.0.404`, ASP.NET Core runtime `10.0.15`. SQL Server 2017 Developer 64-bit `14.0.2150.2`, xác thực Windows qua TCP loopback. Phiên local dùng server cài trực tiếp.
- SQL image của workflow Ubuntu được pin tại SQL Server 2022 CU28 với digest `sha256:4525e3efac9f3e241cb003bb2ff2a82818b502f37e12049d788b1a9fa7e13b7f` ([workflow](../../../.github/workflows/bootstrap.yml)). Kết quả trên image nằm ở mục CI_VERIFIED bên dưới.

## Kết quả local

| Acceptance ID | Expected | Observed | Kết quả | Artifact |
| --- | --- | --- | --- | --- |
| ACC-BASE-001 | Checkout mới, package/tool pins, restore/build tái lập | Clone mới dùng NuGet packages và HTTP cache riêng. Tool restore và locked restore thoát 0, lock hashes giữ nguyên. Build 0 warning, 0 error. | PASS · LOCAL_VERIFIED | `tools.txt`, `restore.txt`, `locks.txt`, `build.txt` |
| ACC-BASE-002 | Dùng framework package upstream, host khởi động theo cấu hình | Patch Serenity core bằng 0. Kestrel trả HTTP 200 với đúng `{"Status":"ok"}`. TestServer kiểm kê đúng một route `GET /health/live`; các đường login, admin, DynamicData, demo và Warehouse thử đều trả 404. | PASS · LOCAL_VERIFIED | `kestrel-smoke.txt`, `test.txt` |
| ACC-BASE-003 | Migration membership chạy trên DB sạch và user seed bền qua restart | CLI migration ghi các version `20141103140000`, `20141111113000`, `20261105120000`. User seed ID 1, `sapi-bootstrap`, bất hoạt. Test xác nhận đúng database, ghi display name synthetic, tạo lại host, chạy lại migration và đọc được giá trị đã ghi qua Serene user service. Một test pass, 0 fail, 0 skip. | PASS · LOCAL_VERIFIED | `kestrel-smoke.txt`, `test.txt` |

## Tái lập local

```powershell
dotnet tool restore
dotnet restore SerenityApi.slnx --locked-mode
dotnet build SerenityApi.slnx --no-restore
dotnet test --project tests/SerenityApi.IntegrationTests/SerenityApi.IntegrationTests.csproj --no-restore --no-build -- --filter-class '*BootstrapTests'
./scripts/New-SyntheticDatabase.ps1
dotnet run --project src/SerenityApi.Web --no-build --no-launch-profile -- --migrate
```

Lần chạy ghi nhận ở trên khởi động DLL đã build bằng `dotnet src/SerenityApi.Web/bin/Debug/net10.0/SerenityApi.Web.dll --urls http://127.0.0.1:<port>` với cổng loopback được chọn lúc chạy. Xem [hướng dẫn bootstrap](../../operations/bootstrap.md) để chuẩn bị biến môi trường, dùng `dotnet run` và kiểm tra HTTP. Xem [upstream baseline](../../references/upstream-baseline.md#baseline-thực-thi-sapi-00a) và [danh mục seed](../../../src/SerenityApi.Web/Upstream/README.md) cho provenance và package/module giữ trong host.

## Artifact local và SHA-256

Các raw output có thể tái tạo trong `artifacts/SAPI-00A/` của checkout tác giả. Thư mục này được Git bỏ qua.

```text
C24AC2805994C1403D68828D3EF2F288D1EBDDE80F33126BB0B4ACB7B9CA081D  build.txt
9292F6A42DE0BA8DE3510AFB8ED8CADF4288F235562DE0BFDEEFA8953FBA2315  environment.txt
37EC398EF478A094E5F8FADB921E0E127A12ABB25D00E5D2ACB8ABF85331294B  kestrel-smoke.txt
E3B0C44298FC1C149AFBF4C8996FB92427AE41E4649B934CA495991B7852B855  kestrel.stderr.log
1887F0B72126B67CF3F08558186118F7A2FDCF174E386E7414DD0F5BF53F243D  kestrel.stdout.log
4F313AA062AB6E18E31FEE6D9B6075758F41DE18C76DC6777FD02E2D55405581  locks.txt
C6B3490C6E08DDA6402BF5F13AC302C73992E7B915ED97901D6E51BEA5A8D0BD  restore.txt
C252013DF4F3553BB37A7FD250D41FE306C57D97F39158A97B866E6A03E888F8  test.txt
B5E4598E1BFF9881442E8F3D761AE2499D2BFD95AE3C1C2413FB55BCD099F7A0  tools.txt
```

## Kết quả CI_VERIFIED

[Run 47310696804](https://github.com/chung6a8m/serenity-api/actions/runs/47310696804) ngày 04/12/2026 lúc 16:53 ICT kiểm chứng PR head `eac47fdc372bfea3f8deeddfda446d5165bffca2` qua checkout merge `bdcca66cf38077fc34397e62026247b6a8375a87`. Runner Ubuntu 24.04 dùng .NET SDK `10.0.404` và SQL Server 2022 Developer CU28 `16.0.4325.4`.

Locked restore và build thành công với 0 warning và 0 error. Toàn bộ suite đạt **8/8 PASS**, 0 fail và 0 skip, gồm 1 bài bootstrap SQL và 7 ca kiểm tra username. Lần chạy này bổ sung bằng chứng CI cho các bước restore/build và bootstrap SQL của ACC-BASE-001–003. Smoke CLI/Kestrel dùng bằng chứng local tại commit `28bf74fca7a8b1c2351358bcdce6f607a53f4b4e`.

[Artifact sapi-00a-bootstrap](https://github.com/chung6a8m/serenity-api/actions/runs/47310696804/artifacts/15828796791) lưu 14 ngày. SHA-256 theo GitHub Actions là `f97aff723a945ee2f501dccd54b568b20beb8c51c4872ca0ef3439bd143e3313`.

Commit ghi bổ sung hồ sơ này chỉ thay đổi Markdown. Kết quả runtime gắn với các SHA đã nêu.

Các lệnh CI nằm trong workflow bootstrap:

~~~bash
dotnet tool restore
dotnet restore SerenityApi.slnx --locked-mode
dotnet build SerenityApi.slnx --no-restore
dotnet test --project tests/SerenityApi.IntegrationTests/SerenityApi.IntegrationTests.csproj --no-restore --no-build
~~~

## Bước kế tiếp

SAPI-00B dùng host và SQL fixture này để kiểm chứng OpenIddict, login cookie, bearer, principal và Warehouse/List. 00A xác nhận migration tiến và đọc lại dữ liệu membership. Nghiệm thu rollback production, xử lý file và các handler ghi dữ liệu thuộc các increment triển khai chức năng tương ứng.

## Closeout sau tích hợp

[PR #1](https://github.com/chung6a8m/serenity-api/pull/1) đã merge vào main tại `ef4f8a6c8e388ca5a7ad33420d395b65003e90d0` ngày 04/12/2026 lúc 17:08:58 ICT. [Main CI 47313169989](https://github.com/chung6a8m/serenity-api/actions/runs/47313169989) (push đúng SHA) hoàn thành thành công; raw job logs cho thấy locked restore/build đạt 0 warning/error và SQL/TestServer **8/8 PASS**, 0 fail, 0 skip. [Artifact 15828074731](https://github.com/chung6a8m/serenity-api/actions/runs/47313169989/artifacts/15828074731) còn hiệu lực tại thời điểm kiểm tra, lưu đến 18/12/2026; digest GitHub Actions `sha256:2857a456340393a0e090e990a8ef2406798017623718338da09014e889e94c37`.

Giữ nguyên provenance CLI/Kestrel và local source ở phần trước. Main CI cuối của milestone trên merge commit SAPI-00C kiểm chứng regression tích hợp. Kết luận `CLOSED` cho 00A, không phải xác nhận production. Xem [closeout milestone SAPI-00](../SAPI-00/closeout.md).

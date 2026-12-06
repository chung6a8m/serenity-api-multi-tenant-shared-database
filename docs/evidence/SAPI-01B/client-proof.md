# SAPI-01B — Biên nhận kiểm chứng hai probe

| Thuộc tính | Giá trị |
| --- | --- |
| Kết quả | `PASS · LOCAL_VERIFIED` |
| Source chạy | [`211209ef512470c4853467f5f8f4868f189968fa`](https://github.com/chung6a8m/serenity-api/commit/211209ef512470c4853467f5f8f4868f189968fa) trên `codex/sapi-01b` |
| Thời điểm | Lượt gốc khoảng 19:42, vòng 1 khoảng 20:04 và vòng 2 khoảng 20:20 ngày 04/12/2026, Asia/Bangkok |
| Source chạy vòng 1 | [`c0df21c943c75113ee9301ae50e1806a6f756ae9`](https://github.com/chung6a8m/serenity-api/commit/c0df21c943c75113ee9301ae50e1806a6f756ae9) |
| Môi trường | Windows x64, Chrome 158.0.8127.89, Node.js 26.13.1, .NET SDK 10.0.404 và runtime 10.0.15, SQL Server 2017 Developer 14.0.2150.2 qua TCP |
| Source chạy vòng 2 | [`2abeb65eac49eec6255b561aa9f91babf78dbbf9`](https://github.com/chung6a8m/serenity-api/commit/2abeb65eac49eec6255b561aa9f91babf78dbbf9) |
| Log gốc | `artifacts/SAPI-01B/client-flow.txt`, SHA-256 `ad09bb4a093df99487af99a5a1e120c625ed928b087d822498e99141803537dd` |

## Lệnh tái lập

Chạy từ thư mục repository với chứng chỉ HTTPS Development được tin cậy và SQL Server local theo [hướng dẫn bootstrap](../../operations/bootstrap.md). Runner tạo rồi dọn database synthetic của lượt chạy. [Runner tại source đã kiểm chứng](https://github.com/chung6a8m/serenity-api/blob/211209ef512470c4853467f5f8f4868f189968fa/scripts/contract-client-proof.mjs)

```powershell
dotnet build src/SerenityApi.Web/SerenityApi.Web.csproj --no-restore
dotnet restore clients/dotnet-probe/SerenityApi.DotnetProbe.csproj --locked-mode
dotnet build clients/dotnet-probe/SerenityApi.DotnetProbe.csproj --no-restore
npm --prefix clients/web-probe ci --ignore-scripts
npm --prefix clients/web-probe run build
node scripts/contract-client-proof.mjs
```

## Console của runner

Phần dưới chép nguyên các dòng console từ log gốc đã đối chiếu SHA-256. Runner thoát mã `0` cả ba lượt. Hai lượt chạy lại ghi `artifacts/SAPI-01B/review/client-flow.txt` và `artifacts/SAPI-01B/review-round-2/client-flow.txt` với cùng SHA-256, nên console dưới đây áp dụng cho cả ba source.

```text
Chrome 158.0.8127.89
Web probe reader: List 200, Retrieve 200, synthetic fixture and field selection match
.NET probe rejects mismatched callback state before exchanging code
.NET probe reader: Refresh succeeded. List 200, Retrieve 200, synthetic fixture and field selection match
Web probe denied: List 403, Retrieve 403, AccessDenied
.NET probe denied: List 403, Retrieve 403, AccessDenied
Web probe rejects mismatched callback state before exchanging code
Web probe used its encrypted access token after restarting Kestrel on the same origin
Web probe rotated its pre-restart refresh token after restarting Kestrel
Web probe shared one refresh across concurrent reads and signed in again after a dropped successful refresh response
SQL confirmed the lost response followed a committed rotation and the original family stayed unrevoked
SQL confirmed the .NET reader committed exactly one refresh across its concurrent callers
```

Kestrel khởi động lại trên cùng origin trước khi browser sử dụng cặp token đã cấp. Ca mất phản hồi giữ lại HTTP 200 của lần rotation thứ hai, chờ browser timeout rồi theo dõi lượt đăng nhập tương tác mới. SQL xác nhận family cũ ở generation `2`, có hai refresh entry đã redeem, một entry kế tiếp còn hợp lệ và chưa có dấu thu hồi. Ca .NET reader xác nhận SQL chỉ có một lần rotation đã commit cho hai caller.

Chrome, restart tiến trình và mất phản hồi được kiểm chứng trên môi trường local. CI chạy SQL integration và build hai probe. Ca mất phản hồi ở transport .NET chưa được chạy trong lượt này.

# Bằng chứng đối soát Create Warehouse sau review PR #16

- **Kết quả** — PASS · LOCAL_VERIFIED. Exit status `0`.
- **Source chạy kiểm chứng** — `2ab474b86bf1f2f5e2b28a344c02cdb1d9659f20`.
- **Thời gian kiểm chứng** — 13:17:36–13:18:21 ngày 05/12/2026, Asia/Bangkok (UTC+07:00).
- **Lệnh** — `node scripts/contract-client-proof.mjs --warehouse`.
- **Môi trường** — Windows NT 10.0.26300.0, Node.js 26.13.1, .NET SDK 10.0.404, Chrome 158.0.8127.108, SQL Server 14.0.2150.2. Kestrel Development và database synthetic riêng do runner tạo.

## Assertions đã chạy

| Ca | EqualityFilter trong request List của Chrome | Create phát sinh sau Compare và thử submit | Số dòng SQL theo mã đã gửi / mã đã sửa |
| --- | --- | --- | --- |
| Cắt phản hồi sau khi Kestrel trả 200 | `{ Code: 'SAPI-WEB-LOST' }` khi form chứa `SAPI-WEB-LOST-EDIT` | 0 | 1 / 0 |
| Trả HTTP 408 sau khi Kestrel trả 200 | `{ Code: 'SAPI-WEB-408' }` khi form chứa `SAPI-WEB-408-EDIT` | 0 | 1 / 0 |

Cả hai ca kiểm tra Save vẫn khóa, giá trị đã sửa vẫn nằm trên form và bộ đếm POST Create giữ nguyên sau `requestSubmit()`. SQL đếm mỗi mã gốc trong phạm vi writer và kiểm tra các mã đã sửa không tồn tại trong database.

- **Đăng nhập lại cùng subject** — Browser dùng luồng PKCE thật. Khi hồ sơ mô phỏng thiếu `Warehouse:Read`, draft được ẩn. Khi hồ sơ thật được tải lại, Compare tiếp tục gửi mã gốc, form giữ dữ liệu đã sửa và số Create tăng 0.
- **Đăng nhập lại khác subject** — Browser dùng luồng PKCE thật. Form cũ và Compare không xuất hiện. Draft mới trống và số Create tăng 0.
- **Phản hồi mô phỏng** — List rỗng vẫn khóa Save. Từ chối xác nhận bỏ draft hoặc Start again giữ trạng thái đối soát. Hai trường hợp này kiểm tra hành vi client.

[Assertion browser tại SHA chạy](https://github.com/chung6a8m/serenity-api/blob/2ab474b86bf1f2f5e2b28a344c02cdb1d9659f20/clients/web-probe/prove-warehouse.mjs#L224-L241) · [Assertion SQL tại SHA chạy](https://github.com/chung6a8m/serenity-api/blob/2ab474b86bf1f2f5e2b28a344c02cdb1d9659f20/scripts/contract-client-proof.mjs#L141-L154)

## Log runner

Log dưới đây chép nguyên các dòng từ `review-e2e.txt` sau khi rà soát thông tin nhạy cảm. SHA-256 của tệp log gốc ở dạng CRLF là `b87fcf93ed85cfec969cbb61d4ac04cb85dfcd0b5d5e09238e14d9b3182ebcf3`.

```text
Chrome 158.0.8127.108
Web: pagination, Create, Retrieve, sparse Update, explicit null, Delete and duplicate validation
.NET: system-browser PKCE, malformed callback rejected, list limits, pagination, CRUD, sparse Update and version conflict
.NET: new and edit preserved a modified draft until explicit discard
.NET: the DPAPI vault resumed the family across processes and rejected a concurrent vault owner
Web: delivered 503 caused no refresh; after a dropped Create response and a Code edit, Compare used the submitted Code without replay
Web: after HTTP 408 and a Code edit, Compare queried the submitted Code and kept Save locked
Web: a simulated empty List and a declined discard both kept Save locked
Web: same-subject sign-in kept the draft hidden while the simulated profile lacked Warehouse:Read
Web: the real profile restored the edits and the original Create comparison without replay
Web: two tabs using one browser cookie each refreshed their own family once
Web: reader received 403 without refresh and could not see the writer-owned row
Web: crossing the client expiry threshold triggered one refresh before the next request
Sessions: web current logout preserved native family, targeted revocation then returned 401 to native
.NET: account switching discarded the draft; reader received 403 and could not see the writer-owned row
Sessions: sign-in as a different subject restored neither the prior draft nor its Create comparison
Sessions: offline web logout cleared client state and reported revocation unconfirmed
Sessions: native logout cleared local state while Kestrel was offline and reported revocation unconfirmed
SQL confirmed one commit for each ambiguous Create, both CRUD rows deleted, and no row for the denied or edited draft code
SQL confirmed one committed rotation in each of three web families, including the family with a dropped response
SQL confirmed the native family rotated once in each process and was revoked
```

## Phạm vi bằng chứng

Browser/Kestrel/SQL chạy local. Workflow bootstrap của PR chạy các kiểm tra CI riêng. [GitHub Actions trên SHA ứng dụng](https://github.com/chung6a8m/serenity-api/actions/runs/47487462156)

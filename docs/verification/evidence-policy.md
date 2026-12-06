# Chính sách kiểm chứng và evidence

## Mục đích

Ghi rõ điều gì đã được đọc, điều gì đã được chạy và giới hạn của kết luận. Tài liệu nền ngày 04/12/2026 không chứa kết quả runtime của ứng dụng; [acceptance matrix](acceptance-matrix.md) bắt đầu ở `NOT_VERIFIED`.

## Các mức bằng chứng

| Nhãn | Ý nghĩa | Không được suy ra |
| --- | --- | --- |
| SOURCE_REVIEWED | Đã đọc source/docs cụ thể, có URL/ref/version | Package restore, host chạy hoặc test PASS |
| LOCAL_VERIFIED | Lệnh/scenario đã chạy trên môi trường local được ghi nhận | Kết quả ở CI hay production |
| CI_VERIFIED | CI job thực chạy đúng source HEAD, có logs/artifacts | Protected CI nếu không có bằng chứng protection/trust boundary |
| NOT_VERIFIED | Chưa có bằng chứng cần thiết | PASS, FAIL hoặc owner acceptance |
| BLOCKED | Không thể thực hiện vì blocker cụ thể đã ghi nhận | Hành vi thành công của case bị chặn |
| FAILED | Đã chạy và quan sát sai expected result | Một lỗi môi trường chưa được phân tích là lỗi sản phẩm chắc chắn |

`PASS`/`FAIL` là kết quả của scenario/run; LOCAL_VERIFIED/CI_VERIFIED là provenance. Không trộn trạng thái source merged với kết quả kiểm chứng runtime.

## Mỗi hồ sơ phải đủ gì?

1. Increment, PR/branch và **full source commit SHA** được kiểm tra.
2. Thời gian chạy có timezone; phiên bản SDK/runtime/packages, OS và SQL server/image digest thích hợp.
3. Exact command hoặc script entry point có thật trong repo; các cấu hình ảnh hưởng kết quả (token lifetime, clock, leeway, page limits, auth schemes).
4. Tiền điều kiện, dữ liệu synthetic, bước thực hiện, expected và observed result.
5. Raw test results/logs/HTTP specimens/SQL snapshots phù hợp, có manifest và hash khi đóng gói.
6. Các case không chạy, skip, blocker, ngoại lệ và lý do; không gộp chúng vào số PASS.

Evidence chỉ có thể đưa ra claim trong phạm vi nó chứng minh. Ví dụ: HTTP 401 đơn lẻ không chứng minh mọi account mutation đã thu hồi token; số lượng token entries không chứng minh request sau commit bị chặn.

## Tiêu chí theo loại thay đổi

| Thay đổi | Kiểm chứng phù hợp |
| --- | --- |
| Markdown/roadmap/ADR | Liên kết nội bộ, tính nhất quán quyết định/phụ thuộc, source attribution, diff/encoding |
| Host/package/bootstrap | Restore/build, khởi động sạch, dependency inventory và lệnh tái lập |
| Claims/authentication/authorization | HTTP integration, anonymous/valid/invalid/forbidden, đúng scheme và đúng identity |
| Refresh/revocation/transaction | SQL thực, state transitions, deterministic concurrency, fault injection và request sau commit |
| OpenAPI/serialization | Payload thật, schema validation/round-trip, SDK compile/run, omitted/null và converters |
| Client flows | E2E thực của client, refresh coordination, logout/user switch, không phụ thuộc corelib |
| Migration/restart/keys | Database state trước/sau, key IDs, restart/recovery và package provenance |

Mock hữu ích cho unit logic, nhưng không thay thế SQL transactions, locking, optimistic concurrency hoặc process restart. Test cạnh tranh dùng barrier/coordination có bằng chứng overlap; sleep tùy ý không đủ chứng minh race đã xảy ra. Dùng time abstraction cho expiry logic và có integration kiểm tra cấu hình thời gian thực của host.

## Final HEAD và tích hợp

- Gắn evidence với SHA thực tế. Nếu source/config liên quan thay đổi sau run, chạy lại kiểm chứng chịu ảnh hưởng và ghi SHA mới.
- Không lặp lại toàn bộ suite chỉ vì một sửa Markdown độc lập; ghi rõ evidence code vẫn trỏ tới source cũ, docs diff không đổi hành vi.
- Sau merge, chạy các kiểm chứng cần thiết để chứng minh bản đã tích hợp theo policy lúc đó. Không gắn nhãn Main CI PASS khi chưa thấy run của main SHA.
- CI bị thiếu capability hoặc không chạy job được ghi BLOCKED/NOT_VERIFIED. Không giả định branch protection hoặc job được bảo vệ khi chưa được xác minh.

## Artifact và dữ liệu nhạy cảm

- Dùng dữ liệu synthetic; tài khoản/mật khẩu thử nghiệm không dùng ở nơi khác.
- Token thật, refresh token, password, private signing/encryption keys và cookie secrets không được xuất trong evidence công khai.
- Che giá trị bí mật nhưng giữ metadata giúp đối chiếu: loại token, token/session identifier đã băm, timestamp, status, audience/scope khi phù hợp.
- Raw outputs tái tạo được đặt dưới `artifacts/` hoặc CI artifact storage; curated report/manifest/links ở `docs/evidence/` khi có run. Không tạo report giả trước khi chạy.
- Artifact có thể hết hạn; ghi retention/location và giữ phần closeout đủ để hiểu kết quả. Khi artifact thiếu, ghi giới hạn thay vì tái khẳng định raw evidence tồn tại.

## Hồ sơ tài liệu ban đầu

Bộ tài liệu nền được kiểm tra như thay đổi tài liệu: links, consistency, encoding và review độc lập. Không có `.NET`, browser, SQL integration hay runtime CI được báo PASS trong commit tài liệu này. Mỗi increment ứng dụng sẽ tạo evidence của chính nó.

## Templates

- [Increment closeout](../templates/increment-closeout.md).
- [Pull request body](../templates/pull-request.md).
- [Patch exception record](../templates/patch-exception.md).

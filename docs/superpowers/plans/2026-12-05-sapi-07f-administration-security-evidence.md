# Kế hoạch SAPI-07F — Administration Security & Evidence Closure

Base `5794a1804355b59c0e85482589498e98f5601e1d` chứa PR #21–#30. Diff sau mốc review chỉ ghi nhận merge ingress. Thực hiện trên checkout hiện tại và gửi một draft PR. Dùng .NET, Kestrel, SQL Server và tooling hiện có. Giữ Serenity 10.12.0, OpenIddict 7.10.1 và API 1.7.0.

## Kiểm tra authority và transaction

- [x] Rà soát lock, canonical principal, permission generation, account revision và session/client lifecycle qua WriteGuard, WarehouseWriteGuard, các writer và evaluator. Ghi trạng thái từng nhánh ACC-USER-007, ACC-ROLE-003 và ACC-PERM-006.
- [x] Kiểm tra phòng thủ trên SQL fixture và ghi checkpoint cho các transaction, stale Version, role virtual source và implication một cấp. Kiểm tra authority sau commit và tác động Version/generation/audit.
- [x] Thêm coverage username case/trim và reserved names, subject sau rename, business FK với snapshot trước/sau cả rollback và delete hợp lệ. Chạy hai lượt proof concurrency với fixture sạch.

## Capabilities

- [x] Xuất ma trận CSV/JSON cho sáu operation Warehouse và 20 operation Administration từ oracle độc lập. Đối chiếu /me, HTTP, OpenAPI, SDK và ghi các tổ hợp scope không cấp được.
- [x] Kiểm quyền thay đổi với cùng bearer, no-store, cookie-only, revoked, outage và own-session. Ghi rõ target policy và optimistic concurrency ở oracle HTTP.

## Audit và IsActive

- [x] Viết SQL tests trước để chứng minh direct transitions, role additions/removals, no-op, rollback khi audit thất bại và full replacement Unicode/retired keys.
- [x] Mở rộng AdministrationAudit bằng cột JSON nullable có giới hạn, lưu tối đa 2.000 thay đổi và giữ audit cùng transaction hiện tại. Chứng minh upgrade và readiness/runtime principal. Giữ thông tin audit nghiệp vụ hiện có.
- [x] Đồng bộ roadmap, acceptance, contract và ADR cho IsActive boolean. Xác nhận true, false, omitted, null và numeric qua HTTP.

## Regression và bàn giao

- [x] Locked restore, build, integration SQL và explicit restore, contract export byte-match, pack/test SDK, tiêu thụ độc lập, browser/native, ingress và lost ACK.
- [x] Lưu structured results, snapshots và receipts đã rà soát vào artifacts/SAPI-07F. Kiểm tra historical evidence có thể truy xuất, lập manifest và checksum, tạo ZIP local.
- [x] Cập nhật closeout, acceptance, runbook và backlog theo evidence. Review độc lập, xử lý findings, kiểm tra diff từ source SHA, tạo draft PR và kiểm GitHub CI. Giữ lịch sử hiện có.

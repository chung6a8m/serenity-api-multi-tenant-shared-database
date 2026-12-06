# SAPI-06 — Capabilities trong /me

Các dòng ghi phần đã kiểm chứng local và giới hạn đã biết. Hồ sơ increment liên kết giữ SHA nguồn, lệnh, môi trường và kết quả. [Ma trận](../../verification/managed-clients-and-administration-acceptance.md) · [Closeout toàn chuỗi](../SAPI-05-07/closeout.md)

| ID | Bằng chứng local và ranh giới |
| --- | --- |
| ACC-ME-001 | Read và Create đối chiếu permission × scope với HTTP. Chưa chạy mọi tổ hợp Update/Delete qua HTTP. [06A](../SAPI-06A/closeout.md) |
| ACC-ME-002 | Catalog Operations sorted/deduplicated đối chiếu metadata/OpenAPI. Admin inventory được mở dần tại 07A–07D. [06A](../SAPI-06A/closeout.md) |
| ACC-ME-003 | Cùng token thấy revoke sau commit. 07A kiểm root thiếu Warehouse scope; 07D kiểm direct và role. [06A](../SAPI-06A/closeout.md) |
| ACC-ME-004 | Registration drift trả 401/no-store. Baseline suite kiểm outage và canonical identity. 07D kiểm A/B/A. [06A](../SAPI-06A/closeout.md) |
| ACC-ME-005 | Snapshot byte-match, DTO .NET 1.2 đọc host mới, hai SDK mới từ chối host thiếu Operations. [06A](../SAPI-06A/closeout.md) |
| ACC-ME-006 | Operation đã công bố vẫn có thể nhận 404 do record scope. 05B kiểm partition, 07E kiểm no replay. [06A](../SAPI-06A/closeout.md) |

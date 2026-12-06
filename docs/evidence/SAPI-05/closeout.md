# SAPI-05 — Managed clients và SDK login

Các dòng ghi phần đã kiểm chứng local và giới hạn đã biết. Hồ sơ increment liên kết giữ SHA nguồn, lệnh, môi trường và kết quả. [Ma trận](../../verification/managed-clients-and-administration-acceptance.md) · [Closeout toàn chuỗi](../SAPI-05-07/closeout.md)

| ID | Bằng chứng local và ranh giới |
| --- | --- |
| ACC-MCLIENT-001 | Manifest Web/Native, URL, scope và xung đột với official application ngoài inventory. [05A](../SAPI-05A/closeout.md) |
| ACC-MCLIENT-002 | Callback và S256 trên HTTP thật, đối chiếu callback native với source OpenIddict pin. [05A](../SAPI-05A/closeout.md) |
| ACC-MCLIENT-003 | Plan không ghi, apply/repeat và rollback trên SQL thật. [05A](../SAPI-05A/closeout.md) |
| ACC-MCLIENT-004 | Adoption, drift và chuyển singular. Lượt 07E nâng từ đúng binary baseline. [05A](../SAPI-05A/closeout.md) |
| ACC-MCLIENT-005 | Credential cũ sau disable/enable, remove/recreate và client khác còn hiệu lực. [05A](../SAPI-05A/closeout.md) |
| ACC-MCLIENT-006 | SQL ordering ở code issuance, exchange, refresh và write. Lỗi cleanup vẫn giữ revocation. [05A](../SAPI-05A/closeout.md) |
| ACC-MCLIENT-007 | Chrome preflight/token/API CORS đúng origin. Regression cookie/CSRF trong suite. [05A](../SAPI-05A/closeout.md) |
| ACC-MCLIENT-008 | Cùng host, Web/Native theo cấu hình runtime, loopback port động, sai state và listener đóng. [05B](../SAPI-05B/closeout.md) |
| ACC-MCLIENT-009 | Cross-client refresh thất bại, refresh vẫn rotate ở client gốc. [05B](../SAPI-05B/closeout.md) |
| ACC-MCLIENT-010 | Cache partition, Windows DPAPI, 503 do SQL offline và Web mất ACK. Native mất ACK refresh qua Kestrel, SQL và DPAPI đạt `LOCAL_VERIFIED` cho cả lệnh refresh và resume lúc khởi động. [05B](../SAPI-05B/closeout.md) · [Proof Native mất ACK](../native-refresh-lost-ack/closeout.md) |

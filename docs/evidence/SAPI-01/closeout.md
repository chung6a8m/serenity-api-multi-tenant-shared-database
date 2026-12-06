# Milestone SAPI-01 — Identity & token lifecycle closeout

**CLOSED — 04/12/2026 (Asia/Bangkok).** Phạm vi: một host Development, dữ liệu synthetic; không phải production release. Source tích hợp cuối: [`7f25cf28e82a944134d1599e7419ca9586e8580a`](https://github.com/chung6a8m/serenity-api/commit/7f25cf28e82a944134d1599e7419ca9586e8580a). Serenity 10.12.0, OpenIddict 7.10.1, EF Core 10.0.15, .NET SDK 10.0.404; mục tiêu 0 patch Serenity core được giữ trong phạm vi 01A–01C.

## Các increment đã tích hợp

| Increment | PR | Kết quả card | Hồ sơ |
| --- | --- | --- | --- |
| SAPI-01A | [#4](https://github.com/chung6a8m/serenity-api/pull/4) | CLOSED — hash migration, CAS, policy/throttle, đổi/reset mật khẩu đang bật | [01A](../SAPI-01A/closeout.md) |
| SAPI-01B | [#5](https://github.com/chung6a8m/serenity-api/pull/5) | CLOSED — persistent family, strict rotation, expiry, recovery contract | [01B](../SAPI-01B/closeout.md) |
| SAPI-01C | [#6](https://github.com/chung6a8m/serenity-api/pull/6) | CLOSED — account/session revision, revoke, durable cleanup, permission generation | [01C](../SAPI-01C/closeout.md) |

## Main CI sau từng merge

| Increment | Merge SHA | Push workflow | SQL/TestServer suite | Artifact |
| --- | --- | --- | --- | --- |
| 01A | `c6fb9fb90448a6837b57d38f07cef50a4926c149` | [47334549616](https://github.com/chung6a8m/serenity-api/actions/runs/47334549616) | 60/60 PASS, 0 fail, 0 skip | [15840531908](https://github.com/chung6a8m/serenity-api/actions/runs/47334549616/artifacts/15840531908) |
| 01B | `0c9b5de054adc7ee3a34965f39f690c6f6e7b562` | [47347481278](https://github.com/chung6a8m/serenity-api/actions/runs/47347481278) | 84/84 PASS, 0 fail, 0 skip | [15848960703](https://github.com/chung6a8m/serenity-api/actions/runs/47347481278/artifacts/15848960703) |
| 01C | `7f25cf28e82a944134d1599e7419ca9586e8580a` | [47357404185](https://github.com/chung6a8m/serenity-api/actions/runs/47357404185) | 110/110 PASS, 0 fail, 0 skip | [15851218654](https://github.com/chung6a8m/serenity-api/actions/runs/47357404185/artifacts/15851218654) |

Reviewer đọc raw job logs `145046467381`, `145090865296`, `145125492254`, đối chiếu checkout SHA, success của workflow/job/steps và artifact metadata. Build server và .NET probe 0 warning/error, web probe build thành công. Ubuntu 24.04, .NET SDK 10.0.404, Node 26.13.1, SQL Server 2022 Developer CU28 16.0.4325.4; image pin bằng digest theo [workflow](../../../.github/workflows/bootstrap.yml). Test chạy SQL thật theo `dotnet test --project tests/SerenityApi.IntegrationTests/SerenityApi.IntegrationTests.csproj --no-restore --no-build`. 110/110 là suite tích hợp cuối, không cộng số test ở các mốc.

| Artifact | SHA-256 theo GitHub Actions | Expiry UTC |
| --- | --- | --- |
| 15840531908 | `2c19205853ec840384ce3c913b70dc586bacead50316b9830c929ea84068028c` | 2026-12-18T12:30:09Z |
| 15848960703 | `240851fad8032cfd6ce4e389868cedd99e13092909f6778a293767bd4cc558a8` | 2026-12-18T13:51:35Z |
| 15851218654 | `f4789105e18e0bda1e47a107b0bbbf12b2309c8122806bb88bb135328bd95f77` | 2026-12-18T14:48:53Z |

PR #6 final HEAD `cc13dd5aedb13874d046a9a0828f2ba96ceb5e30` có [PR CI 47355053644](https://github.com/chung6a8m/serenity-api/actions/runs/47355053644) 110/110, checkout `53e40f55cce406fe4f984e4ce33b3611af76b0b4`. Git tree của checkout này và merge SHA cuối đều là `2306e273a9421a9058f68c6dd69ce8b33548bfc5`. Main CI chạy trực tiếp SHA merge và hoàn tất 110/110. Cả chín review thread của PR #4–#6 đã resolved. Các findings về family mới cấp ngày 29, cookie tuyệt đối 30 ngày, mint lại family từ cookie gốc sau revoke và cleanup diagnostics đã có hồi quy trong hồ sơ con. Phần thay đổi kể từ baseline SAPI-00 thuộc ứng dụng, tests, client probes, scripts và docs, không thấy patch core hay thay pin dependency trong diff.

## Acceptance và các kết quả bảo mật

Đối chiếu [ma trận nghiệm thu](../../verification/acceptance-matrix.md) hiện hành, giữ nguyên kỳ vọng và provenance của từng dòng.

| Nhóm | ID | Kết quả trong scope |
| --- | --- | --- |
| Membership | ACC-MEMBER-001–006 (6 ID) | PASS — legacy rehash sau xác minh, CAS không ghi đè reset, policy/throttle, đổi/reset đang bật; các đường đóng bị từ chối |
| Token | ACC-TOKEN-001–010 (10 ID) | PASS — PKCE/client binding, expiry 5 phút/7 ngày/30 ngày tính từ lần login tương tác, strict rotation/replay/race, persisted store/Development keys, token/grant validation, canonical identity; lost ACK trên Chrome |
| Revocation | ACC-REVOKE-001–011 (11 ID) | PASS — family/client và revoke-all, account revision atomic, durable guard/outbox, cleanup retry, race, outage fail-closed, cookie deadline và permission generation |
| Mutation | ACC-MUTATION-001/002/003/006 | Bốn dòng PASS theo proof LOCAL_VERIFIED đã ghi; không suy rộng sang mọi biến thể mutant có thể có |
| Mutation chia sẻ | ACC-MUTATION-004 | Nhánh cache quyền có LOCAL_VERIFIED; mutant username vẫn NOT_VERIFIED |

27 ID chức năng và bốn dòng mutation riêng của SAPI-01 đã ghi PASS trong phạm vi ma trận hiện hữu; ACC-MUTATION-004 chỉ có bằng chứng một phần. Đây là số ID nghiệm thu, không phải số test tự động. Các test server CI không tự chứng minh lại browser/process/mutation local; giữ đúng provenance ở từng closeout con. Không đổi các acceptance còn NOT_VERIFIED.

### Semantics được bàn giao

- JWT access 5 phút (được ký và mã hóa); refresh idle 7 ngày, absolute 30 ngày gắn với t0 của lần đăng nhập tương tác. Không reset deadline khi cấp family mới từ cookie cũ, kể cả ngày 29. Cookie sensitive action, renewal và code exchange cũng bị chặn tại absolute deadline.
- Refresh strict, `RefreshTokenReuseLeeway = null`: generation/redeem/issuance cùng transaction; replay đã xác nhận chặn family, cả khi cleanup OpenIddict lỗi. Client single-flight; lost refresh ACK không retry mù, yêu cầu đăng nhập lại.
- Revoke family yêu cầu xác thực mới cho cùng browser login/client, không vô tình thu hồi client khác; logout UI kết thúc browser login và các family gắn với nó. Revoke-all, password change/reset và deactivate/delete thay revision hoặc durable guard đúng transaction; hậu duệ cũ bị từ chối ở request mới sau commit. In-flight response có thể đến sau commit nhưng token cũ bị chặn khi sử dụng.
- Permission service Serenity áp dụng generation đã commit; fail-closed khi security authority không khả dụng, phân biệt 503 với 401/403. Account/session guard là lớp chặn có thẩm quyền, cleanup pending không đồng nghĩa revoke thất bại hoặc hoàn tất cleanup.
- Chứng minh giữ native Serenity và official OpenIddict stores; không mở rộng sang custom core fork hay production topology.

## Giới hạn và handoff

- Browser/Chrome Kestrel, process restart/recovery, mutation red runs và local SQL/Release proofs giữ LOCAL_VERIFIED theo hồ sơ con; reviewer closeout không tự chạy lại hoặc đọc toàn bộ raw local logs. CI artifact metadata/digest đã đối chiếu nhưng archive chưa được tải, giải nén và băm lại. Không tuyên bố Protected CI.
- Admin create, signup, directory, public reset đóng; trusted reset trên tài khoản hiện hữu và fixture SQL cho deactivate/delete là phạm vi đã kiểm chứng, không suy ra admin UI production. Setup-required completion chưa có; chỉ bật khi có luồng xác thực giới hạn và proof. Trusted forwarded headers/IP throttle qua ingress còn phải chứng minh trước production.
- Mất ACK refresh được chứng minh trên Chrome, .NET transport lost-ACK chưa chạy. Restart dùng Development certificate store; production signing/encryption/Data Protection key rollover, backup/restore, backlog aging/alerts và cutover thực từ binary 01B đã đăng nhập giữ phạm vi SAPI-04A / deployment tương ứng, chưa được chứng minh.
- ACC-REVOKE-012 (race revoke với Warehouse write thật) giữ NOT_VERIFIED, thực hiện ở SAPI-03A; contract/SDK, header CSRF skip/CORS và endpoint inventory còn theo SAPI-02A–02C. Không tuyên bố production acceptance hay đầy đủ CRUD.
- **Tiếp theo: SAPI-02A — Biên HTTP, scheme và CSRF**, trạng thái NOT_STARTED. [Roadmap](../../roadmap/README.md) và [increment cards](../../roadmap/increments.md#sapi-02a--biên-http-scheme-và-csrf). Không triển khai SAPI-02A trong closeout này.

Closeout chỉ cập nhật Markdown (README, roadmap, acceptance summary và evidence), giữ nguyên mọi acceptance row, application source, dependencies, test và workflow. Theo [evidence policy](../../verification/evidence-policy.md#final-head-và-tích-hợp), evidence runtime gắn với SHA thực tế đã chạy, không sử dụng docs commit như SHA của run cũ.

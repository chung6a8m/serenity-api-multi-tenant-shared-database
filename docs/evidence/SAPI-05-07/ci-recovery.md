# CI recovery — SAPI-05–07F / PR #32

## Phạm vi

SQL gate trước đó bị chặn bởi registry trả `manifest unknown`. PR #32 chuyển **riêng synthetic CI** từ SQL Server 2022 CU28 sang CU27-GDR1, pin registry digest, kiểm platform/digest trước build và dùng `--pull=never`. Không đổi source ứng dụng, test, retry, assertions, skip policy, acceptance contract hay production baseline. Xem [PR #32](https://github.com/chung6a8m/serenity-api/pull/32), [workflow tại source tích hợp](https://github.com/chung6a8m/serenity-api/blob/74ac9e6747d8e6ecdd21e4c25d2800b5417eacf0/.github/workflows/bootstrap.yml), [bootstrap](../../operations/bootstrap.md).

## PR regression — CI_VERIFIED

| Metadata | Giá trị |
| --- | --- |
| PR head | `71b20ceb870f1094caae3dec426258192134c2f3` |
| Checkout (PR merge ref) | `79d416bbb23b33e32f32f2004863cd7cf2c2def9` |
| Git tree (cả hai SHA) | `1925ee4275ab8e1b019a320397ce52f7d70f716b` |
| Run / attempt / job | [47544657009](https://github.com/chung6a8m/serenity-api/actions/runs/47544657009) / 1 / 145750457908 |
| Thời gian | 05/12/2026 23:53:51 ICT – 23:59:34 ICT (run metadata) |
| Toolchain | Ubuntu 24.04, .NET SDK 10.0.404, Node 26.13.1 |
| SQL image | `mcr.microsoft.com/mssql/server:2022-CU27-GDR1-ubuntu-22.04` |
| Registry digest | `sha256:cf8f0ab2ebe61feec2eed2629061a07d247f791c2a8ddda74a4ac9f06a291718` |
| Image ID | `sha256:7fb2139341715e8a71843cfc2f02bab6e95f1c52c0fa9f9a6b2e7b761f060780` |
| Platform / SQL actual | linux/amd64 / 16.0.4305.5 Developer Edition (64-bit) |

Workflow chạy locked restore/build, publish host, OpenAPI byte comparison, generated SDK/fixture check, contract compatibility, SDK tests/pack, web/.NET probes và `dotnet test --project tests/SerenityApi.IntegrationTests/SerenityApi.IntegrationTests.csproj --no-restore --no-build` với SQL Server thật. Lệnh test kết nối DB synthetic; credential tạo riêng và mask.

| Gate | Kết quả |
| --- | --- |
| Image pull / inspect / SQL startup | PASS |
| Locked restore/build, publish, OpenAPI/SDK checks | PASS |
| Contract tooling | 6/6 PASS |
| TypeScript SDK | 23/23 PASS |
| .NET SDK | 30/30 PASS |
| Web probe | 4/4 PASS |
| .NET probe | Restore/build PASS |
| SQL/TestServer | 282 total; 281 PASS, 0 FAIL, 1 explicit skip |
| Host/SDK packages | PASS |

Skip duy nhất: `SerenityApi.IntegrationTests.RefreshLifecycleTests.RestoredSnapshotRequiresOfflineInvalidationBeforeReopeningTraffic` (explicit filtering). Không tính skip vào PASS. Workflow CI xuất console summary, không xuất TRX từng test; không dùng số tổng để tuyên bố đã đối chiếu từng testcase hoặc raw authority receipts.

### Artifact integrity

Đã tải hai ZIP, đối chiếu SHA-256 với GitHub artifact metadata, CRC OK, kiểm nội dung.

| Artifact | SHA-256 (ZIP) |
| --- | --- |
| [sapi-bootstrap / 15943067648](https://github.com/chung6a8m/serenity-api/actions/runs/47544657009/artifacts/15943067648) | `409b85f2f898b95d7a6a288d687cd94e57a84f94e8690127aa051ea22f41e9d1` |
| [sapi-host / 15942967737](https://github.com/chung6a8m/serenity-api/actions/runs/47544657009/artifacts/15942967737) | `0a2ee6448f4c7811791e00c12be12bff72b488a27673ea01a716bd03724733c3` |

Retention: tới 19/12/2026 16:59 UTC theo metadata. Raw `sql-image-pull.txt`, `sql-image.txt`, `sql.txt`, `tests.txt` được đọc trực tiếp; digest/version/count khớp job logs. Hai bản `package-manifest.json` khớp byte; source là PR merge ref, workingTreeClean true, 140/140 file publish khớp hash, không thiếu/thừa file. Hash OpenAPI: `751378bbdd02d8f25782a43241ba5bc274cf92e8122b9f06bedabca1bcf98297`. Hai SDK pack 1.7.0 có trong bootstrap ZIP: .NET `25ca43694463652b5a5e809b0db386173d9e1da4392629b5fb9461eb4d708925`, TypeScript `71ecbfc412d9d6c4d3209d83051be4034d5524db1c235596872384220a992760`. [Review receipt trên PR](https://github.com/chung6a8m/serenity-api/pull/32#issuecomment-7441809055).

## Main integration — CI_VERIFIED

PR #32 đã merge với expected head SHA vào `74ac9e6747d8e6ecdd21e4c25d2800b5417eacf0`, Git tree `1925ee4275ab8e1b019a320397ce52f7d70f716b` khớp PR tree đã chạy. Main push thực sự chạy trên merge commit, không suy từ PR status.

| Metadata | Giá trị |
| --- | --- |
| Main source / checkout | `74ac9e6747d8e6ecdd21e4c25d2800b5417eacf0` |
| Run / attempt / job | [47545388352](https://github.com/chung6a8m/serenity-api/actions/runs/47545388352) / 1 / 145752734035 |
| Thời gian | 06/12/2026 00:01:32 ICT – 00:06:44 ICT (run metadata) |
| Conclusion | SUCCESS; tất cả steps success |
| Toolchain | Ubuntu 24.04.5 LTS, .NET SDK 10.0.404, Node 26.13.1 |
| SQL actual | 16.0.4305.5 Developer Edition (64-bit), linux/amd64; registry digest và image ID khớp PR |

| Gate | Main result |
| --- | --- |
| Image pull/inspect/SQL startup | PASS |
| Locked restore/build/publish | PASS, solution build 0 warning, 0 error |
| OpenAPI export/byte-match, generated SDK/fixture | PASS |
| Contract tooling | 6/6 PASS (job log) |
| TypeScript SDK | 23/23 PASS |
| .NET SDK | 30/30 PASS |
| Web probe | 4/4 PASS |
| .NET probe | Restore/build PASS |
| SQL/TestServer | 282 total, 281 PASS, 0 FAIL, 1 explicit skip (cùng restore case), 3m33s237ms |
| Bootstrap/host artifacts, SDK packs | PASS |

### Main raw artifact integrity

| Artifact | SHA-256 (ZIP) |
| --- | --- |
| [sapi-bootstrap / 15943542890](https://github.com/chung6a8m/serenity-api/actions/runs/47545388352/artifacts/15943542890) | `c188018de02b52c25bb4b9c7f7503c53f5c83bdc99dcbe6f3465b43925e9c62f` |
| [sapi-host / 15942744400](https://github.com/chung6a8m/serenity-api/actions/runs/47545388352/artifacts/15942744400) | `7ab89db47a8debc9238df8a424cbb640e7309806d113d19c236dd9d24144b6d1` |

Đã tải cả hai ZIP và kiểm SHA-256 so với GitHub metadata, CRC OK; retention tới 19/12/2026 17:06 UTC. Bootstrap 21 entries file; host 141 entries file gồm manifest và 140 file dưới `publish/`. Hai bản manifest khớp byte, source Main đúng full SHA, workingTreeClean true. Đối chiếu chính xác tập đường dẫn tương đối và từng hash: 140/140, không thiếu/thừa. Manifest SHA-256 `9d63a7df08c6ea1dfa9c442c684bf61d05ce44b96cdbeb7a496ec2ec9231c0de`.

| Raw entry | SHA-256 |
| --- | --- |
| `sql-image-pull.txt` | `af7562e895884189548665306293ffbba62bd42e101ca30ccfef8e9fe2718db1` |
| `sql-image.txt` | `71d686e30d98379a081be6c45d8e4ce607c95fa11347d16a5ffe44ca830e209c` |
| `sql.txt` | `63893572fd1eaf07d17eebf1fee9e7221045d5626f973b2cdd79e723d96454da` |
| `tests.txt` | `1516ea18054ca93b9f2378f6e4b5ae0d81556744accb1b67005c6de412f8ec34` |
| `api-v1.openapi.json` | `751378bbdd02d8f25782a43241ba5bc274cf92e8122b9f06bedabca1bcf98297` |
| `sdk-packs/SerenityApi.Sdk.1.7.0.nupkg` | `64670d8998d7c7d1736e1982a64127d7308b8f8be7b4267187bcb2254a65ddda` |
| `sdk-packs/serenity-api-sdk-1.7.0.tgz` | `71ecbfc412d9d6c4d3209d83051be4034d5524db1c235596872384220a992760` |

Raw pull, inspect, SQL version và test summaries khớp job logs. OpenAPI hash khớp `api-v1.sha256` và PR; package-lock hash khớp PR. So sánh manifest publish với PR, 138/140 file có hash giống nhau; hai file host DLL/PDB khác hash giữa hai lần publish (không khẳng định binary reproducibility; mỗi package được xác minh theo manifest của chính nó). .NET SDK pack cũng có hash riêng từng run. Không có TRX từng test từ CI, và Main không chạy bước contract compatibility chỉ dành cho PR có base SHA; bước này đã PASS trên PR #32 cùng tree.

**Kết luận:** blocker SQL image đã được đóng cho CI synthetic; ACC-EXTOPS-003 có thêm Main regression evidence `CI_VERIFIED`. Không xác nhận protected CI, không nâng các proof local riêng lên CI_VERIFIED.

## Ranh giới evidence

- Regression CI trên PR và Main merge commit đã đạt `CI_VERIFIED`; chưa xác nhận protected CI.
- 46 ID và các oracle bổ sung SAPI-07F giữ evidence local từng SHA/môi trường; không nâng đồng loạt thành CI_VERIFIED. Browser/Kestrel process, DPAPI, lost ACK native, restore explicit, key rollover, binary upgrade/rollback và mutation giữ mức đã ghi trong closeout tương ứng; production/topology và mutants chưa kiểm giữ NOT_VERIFIED.
- Việc cập nhật tài liệu Markdown độc lập không đổi hành vi; provenance runtime gắn với SHA đã thực chạy, không gắn nhầm cho commit tài liệu.
- CU27-GDR1 là lựa chọn tạm thời CI synthetic; cần kiểm lại CU28 hoặc pin mới được hỗ trợ khi registry phục hồi.

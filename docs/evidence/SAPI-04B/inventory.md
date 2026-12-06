# Kiểm kê nguồn và artifact SAPI-04B

Baseline source `56dd089313f0ae54e5f3b3bfa26fd6ab4b0820b3` có 253 đường dẫn đã track. Git tree và các object chứa cấu hình build, lock file, contract, migration và giấy phép được ghi trong [source manifest](source-manifest.json). Các object ID của Git dùng dữ liệu đã chuẩn hóa trong repository. Các SHA-256 của artifact dùng byte từ đợt build cụ thể. [Artifact manifest](artifact-manifest.json)

## Dependency và giấy phép

| Phạm vi baseline | Nguồn đối chiếu | Kết quả |
| --- | --- | --- |
| Host | [Package pins](../../../Directory.Packages.props), [NuGet feed](../../../NuGet.config), [host lock](../../../src/SerenityApi.Web/packages.lock.json) | 77 package ID/version được resolve, gồm 54 package xuất hiện trong `SerenityApi.Web.deps.json` của bản publish. |
| .NET SDK và CLI | [SDK lock](../../../clients/dotnet-sdk/packages.lock.json), [CLI lock](../../../clients/dotnet-probe/packages.lock.json) | 0 và 2 NuGet package. Project reference từ CLI đến SDK nằm trong lock graph. |
| Test .NET | [Integration lock](../../../tests/SerenityApi.IntegrationTests/packages.lock.json), [SDK test lock](../../../tests/SerenityApi.SdkTests/packages.lock.json) | 113 và 19 NuGet package. Ba gói khai báo `OSMFEULA.txt` (`Json.More.Net 3.1.0`, `JsonPointer.Net 7.1.0`, `JsonSchema.Net 9.7.1`) thuộc graph test. |
| TypeScript SDK | [npm lock](../../../clients/typescript-sdk/package-lock.json) | TypeScript 6.0.3 (Apache-2.0) phục vụ build. |
| Web probe | [npm lock](../../../clients/web-probe/package-lock.json) | TypeScript 6.0.3, Playwright Core 1.57.0 (Apache-2.0) và oauth4webapi 3.8.9 (MIT). |
| Toolchain | [SDK manifest](../../../global.json), [.NET tool manifest](../../../.config/dotnet-tools.json), [workflow](../../../.github/workflows/bootstrap.yml) | Build baseline dùng .NET SDK 10.0.404 và framework `net10.0`. Workflow pin Node 26.13.1. Manifest pin sergen 10.12.0 và dotnet-ef 10.0.15. |

Đã đối chiếu 133 cặp NuGet ID/version duy nhất từ cả năm lock graph với archive trong cache qua `NuGet.Packaging.PackageArchiveReader.GetContentHash` của SDK đã pin. NuGet dùng content hash của nội dung package cho lock file và xử lý riêng metadata chữ ký. Kiểm kê `.nuspec` ghi nhận 98 MIT, 28 Apache-2.0, 1 BSD-2-Clause và 1 URL Apache-2.0 (`FastMember 1.5.0`). Năm package khai báo tệp license, gồm ba `OSMFEULA.txt`, `NUglify 1.23.7` và `Microsoft.Data.SqlClient.SNI.runtime 7.1.2`. Cả năm tệp có trong archive tương ứng. [Cách NuGet tính content hash](https://github.com/NuGet/NuGet.Client/blob/d3a633a04da7cd83900498334ec5e7650a52fa86/src/NuGet.Core/NuGet.Packaging/PackageArchiveReader.cs#L460)

## Source provenance và patch register

| Thành phần | Pin và bằng chứng |
| --- | --- |
| Serene application seed | Tag Serenity 10.12.0, commit `96f7432b8a8616bc545c010dcc47346d38a6c21b`. Các Row, permission key, dịch vụ người dùng, khởi tạo và migration tiếp tục được bảo trì ở tầng ứng dụng. [Danh mục seed](../../../src/SerenityApi.Web/Upstream/README.md) · [Serene MIT license](../../../src/SerenityApi.Web/Upstream/Serene-LICENSE.md) · [Serenity notices](../../../src/SerenityApi.Web/Upstream/Serenity-NOTICE.md) |
| Serenity framework | `Serenity.Extensions`, `Serenity.Net.Core`, `Serenity.Net.Services`, `Serenity.Net.Web` đều resolve 10.12.0. Metadata NuGet ghim commit `e768fb1a49dd2e1bb1b07b731a35b980f050888b` và MIT. SHA-256 của cả bốn DLL publish khớp entry `lib/net10.0` trong archive đã khóa. |
| OpenIddict baseline | Chín DLL resolve 7.10.1. Metadata NuGet ghim commit `101aeb482264eed64c1b4b34bf8be11a50ff826b` và Apache-2.0. SHA-256 của chín DLL publish khớp entry tương ứng trong archive đã khóa. |
| Serenity core patch register | **0 patch**. Solution dùng project của ứng dụng và test, restore framework từ NuGet.org qua lock, không có binary/framework patch được track. Kiểm chứng DLL publish thuộc `LOCAL_VERIFIED`; việc đối chiếu source tree và manifest thuộc `SOURCE_REVIEWED`. [Solution](../../../SerenityApi.slnx) · [Baseline upstream](../../references/upstream-baseline.md) |

Publisher framework-dependent tạo thư mục runtime với assets của package. Tệp license/notice của Serene được giữ trong source. Đối chiếu với upstream tại commit seed cho thấy nội dung giấy phép và notices tương đương sau chuẩn hóa BOM, xuống dòng và khoảng trắng cuối dòng. Thư mục `publish/` của hai rehearsal chứa runtime assets. Khi tạo gói phân phối, chuyển các tệp attribution cùng bản phát hành và kiểm tra thêm điều khoản cùng notices của runtime/native assets theo đích phân phối. Kiểm kê hiện tại ghi metadata và tệp quan sát được cho môi trường synthetic.

## Đối chiếu artifact khi bàn giao

`Publish-SapiHost.ps1 -OutputDirectory artifacts/sapi-04b/baseline` đã tạo manifest từ checkout sạch trên Windows 10.0.26300. Local đã kiểm 140 đường dẫn, gồm đối chiếu cả danh sách file và SHA-256 từng file, trước khi lập biên nhận. Tệp đầy đủ tại `artifacts/sapi-04b/baseline/package-manifest.json`. SHA-256 của manifest và của DLL entry point nằm trong [artifact manifest](artifact-manifest.json).

Git xác minh chính xác source inputs với `git rev-parse '<SHA>:<đường dẫn>'` và tree với `git rev-parse '<SHA>^{tree}'`. Dùng output directory mới khi publish lại. Giữ file `package-manifest.json` cùng bundle và so SHA-256 của từng file với manifest của bundle. SDK, OS và build path có thể ảnh hưởng byte của bản publish tái lập. [Lệnh publish và kiểm tra hash](../../operations/sapi-04a-recovery.md#publish-migration-và-start)


Candidate `4ea0a9e61c675b39f42d282bd39e6fb0cc6608e6` dùng OpenIddict `8.0.0-preview.8.3250`, metadata kho nguồn `298c8423d26ad80c34d5fdb56cb9d8d554bee391` và Apache-2.0. Bản candidate cũng có 140/140 publish path và SHA-256 khớp, 133 content hash NuGet, 54 package trong runtime deps và 13 DLL đối chiếu byte với package đã khóa. Cả hai bản publish có 28 asset Serenity.Extensions gốc khớp byte và 34 bản Brotli/Gzip khớp sau giải nén. Candidate nuget restore trên Windows ghi host lock ra CRLF. Git object lưu LF và giữ cùng nội dung JSON. `packagesLockSha256` trong manifest gắn với lock tại thời điểm publish. [Nguồn candidate OpenIddict](https://github.com/openiddict/openiddict-core/tree/298c8423d26ad80c34d5fdb56cb9d8d554bee391)
Các manifest đầy đủ ghi mọi đường dẫn và checksum của bản publish. Hai hồ sơ máy đọc được tại trang này ghi các pin, tree/object ID và SHA-256 của từng asset tải xuống. ZIP của mỗi gói chứa manifest đầy đủ và giấy phép đi kèm ngoài cây `publish/`. Manifest candidate được tạo tại `artifacts/sapi-04b/candidate-final/package-manifest.json`. Tạo manifest mới bằng publisher từ commit candidate để đối chiếu build khác.

Tải đúng hai ZIP đã dùng từ [GitHub Release evidence v1](https://github.com/chung6a8m/serenity-api/releases/tag/sapi-04b-evidence-v1) và xác minh tệp theo [runbook bàn giao](../../operations/sapi-04b-handoff.md#tái-lập-từ-đúng-bản-đã-kiểm-chứng).

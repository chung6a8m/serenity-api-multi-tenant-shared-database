# Vòng đời xác thực, phiên và thu hồi quyền truy cập

Ngày chốt thiết kế: **2026-12-04**. Phạm vi: `serenity-v10-api`.

Đây là đặc tả triển khai và nghiệm thu. Tại thời điểm lập tài liệu, ứng dụng chưa được triển khai; các kiểm chứng chạy thật trong [ma trận nghiệm thu](../verification/acceptance-matrix.md) đều là `NOT_VERIFIED`. Việc đọc được mã nguồn chứng minh hành vi của phiên bản nguồn, chưa chứng minh cấu hình ứng dụng, giao dịch SQL hoặc hành vi đồng thời của hệ thống sẽ triển khai.

## 1. Nền tảng và ranh giới trách nhiệm

Thiết kế giữ **.NET 10**, **Serenity 10.12.0 và mã nguồn Serene trong cùng tag**, với commit nguồn bất biến `96f7432b8a8616bc545c010dcc47346d38a6c21b`. Không suy ra rằng gói `Serene.Templates` có cùng số phiên bản. Mục tiêu là không sửa Serenity core; phần tích hợp nằm trong mã ứng dụng, cấu hình và các điểm mở rộng được hỗ trợ. Xem [kiến trúc](../architecture/overview.md), [quyết định](../decisions/owner-decisions.md) và [roadmap](../roadmap/increments.md).

Một host ASP.NET Core phục vụ giao diện đăng nhập Serene tối thiểu, admin UI tùy chọn, OpenIddict authorization server và business API. UI tiếp tục đăng nhập bằng cookie. API xác thực bằng bearer qua scheme riêng; một cookie hợp lệ không thay thế access token trên route API. Người dùng, role và permission hiện có của Serene tiếp tục là nguồn dữ liệu chính.

OpenIddict dùng store EF Core chính thức qua một `AuthDbContext` thường, chỉ quản lý application/client, scope, authorization và token. Không thay kho người dùng bằng `IdentityDbContext`, không sao chép role/permission thành một hệ thống quyền thứ hai. **OpenIddict 7.10.1 là phiên bản ứng viên**; nguồn của tag và commit `101aeb482264eed64c1b4b34bf8be11a50ff826b` đã được đối chiếu, nhưng chỉ được coi là pin triển khai sau restore, build và proof trên .NET 10 trong `SAPI-00A/00B/01B`. [Nguồn OpenIddict 7.10.1](https://github.com/openiddict/openiddict-core/tree/101aeb482264eed64c1b4b34bf8be11a50ff826b).

| Thành phần | Trách nhiệm của thiết kế |
| --- | --- |
| Membership Serene | Đọc tài khoản hiện tại; xác minh mật khẩu; kích hoạt/vô hiệu hóa; chính sách đăng nhập và thiết lập tài khoản |
| OpenIddict server và store chính thức | Xử lý giao thức; code, PKCE, client, scope; phát hành, rotation và trạng thái token/grant |
| Lớp bảo vệ trạng thái tài khoản của ứng dụng | `SecurityRevision`, trạng thái tài khoản, trạng thái phiên/family; đọc có thẩm quyền ở access và refresh |
| Lớp nối principal | Chuyển `sub` ổn định thành người dùng Serene hiện tại, username chuẩn hiện tại và `ClaimTypes.NameIdentifier` |
| Handler nghiệp vụ Serenity | Permission hiện tại, giới hạn bản ghi, kiểm tra dữ liệu và transaction nghiệp vụ |
| Client độc lập | PKCE/state/nonce, lưu token phù hợp nền tảng, một lần refresh tại mỗi thời điểm, xử lý hết phiên |

Các tên bảng/claim riêng trong tài liệu mô tả trách nhiệm, chưa đóng băng schema SQL hoặc tên lớp C#. Schema thực tế, vị trí handler và thứ tự pipeline phải được lưu cùng bằng chứng của increment triển khai.

## 2. Quy trình đăng nhập và cấp token

Luồng được chọn là **Authorization Code + PKCE S256**. Client public, gồm trình duyệt và ứng dụng .NET phân phối tới máy người dùng, không nhúng client secret. Mỗi client có `client_id`, redirect URI, origin và scope được đăng ký riêng. Redirect URI phải khớp đăng ký chính xác; URI loopback của native client chỉ dùng ngoại lệ tiêu chuẩn khi thư viện và đăng ký đã hỗ trợ, không mở wildcard tùy ý. Baseline không bật implicit flow hoặc password grant. Các ràng buộc này theo [RFC 9700, phần 2 và 4.1](https://datatracker.ietf.org/doc/html/rfc9700), [RFC 7636](https://datatracker.ietf.org/doc/html/rfc7636) và [RFC 8252](https://datatracker.ietf.org/doc/html/rfc8252).

1. Client tạo verifier, challenge S256 và state riêng cho lần đăng nhập; nếu dùng OpenID Connect thì tạo và kiểm tra nonce theo thư viện client. Callback gắn với đúng lần yêu cầu và đúng issuer.
2. Authorization endpoint kiểm tra client, redirect URI, response type, scope và PKCE trước khi tiếp tục. Những tham số không hợp lệ không được biến thành redirect tới một địa chỉ chưa xác minh.
3. Người dùng đăng nhập qua UI cookie Serene. Xác minh mật khẩu thành công chưa đủ để phát hành cookie hoặc code: ứng dụng còn phải áp dụng trạng thái tài khoản, `IPasswordSignInPolicy` và mọi bước thiết lập/xác minh bổ sung đang được bật.
4. Nếu cookie đã có, authorization endpoint vẫn kiểm tra người dùng hiện tại và lớp bảo vệ trạng thái; một cookie cũ không cho phép tài khoản đã bị vô hiệu hóa hoặc đã đổi revision lấy token mới.
5. Sau khi hoàn tất chính sách và consent tương ứng, server tạo principal và phiên/family, rồi phát code. Code chỉ được đổi bởi đúng client, redirect URI và verifier; code dùng một lần.
6. Token endpoint kiểm tra lại trạng thái trước khi cấp access token và, khi scope/chính sách cho phép, refresh token. Client dùng access token để gọi API; ID token chỉ phục vụ kết quả đăng nhập OpenID Connect.

Ở nguồn Serene đã pin, `AccountPage.Login` gọi password validator rồi tạo principal và đăng nhập cookie. Việc đăng ký một policy vào DI không tự thêm policy đó vào đường thực thi. Ứng dụng phải nối rõ các lời gọi policy trước sign-in/cấp code, đồng thời chứng minh đường tạo tài khoản, reset và authorization với cookie không bỏ qua bước bắt buộc. `IPasswordGrantPolicy` là điểm mở rộng cho luồng mật khẩu không tương tác; sự tồn tại của interface này không phải lý do bật password grant. [AccountPage](https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/serene/src/Serene.Web/Modules/Membership/Account/AccountPage.cs), [IPasswordSignInPolicy](https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/common-features/src/extensions/Modules/Membership/PasswordSignIn/IPasswordSignInPolicy.cs), [IPasswordGrantPolicy](https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/common-features/src/extensions/Modules/Membership/PasswordSignIn/IPasswordGrantPolicy.cs).

## 3. Principal và quyền hiện tại

`sub` phải biểu diễn ID tài khoản ổn định, dùng định dạng bất biến theo culture. Không dùng username hoặc email làm khóa sở hữu phiên. Sau khi xác thực token, ứng dụng lấy người dùng hiện tại bằng ID này; tài khoản không tồn tại hoặc không còn hoạt động bị từ chối. Đổi username không tạo một danh tính mới, và cấp lại username cũ cho người khác không chuyển quyền sở hữu token.

Proof `SAPI-00B` kiểm tra danh tính trước/sau đổi username bằng access token còn hạn đã cấp trước đổi tên, rồi bằng đăng nhập lại và code grant mới, cùng Warehouse List chỉ đọc. `SAPI-00C` bổ sung Retrieve và hai probe web/.NET. Dùng refresh token được cấp trước đổi tên thuộc `SAPI-01B`; không yêu cầu refresh hoàn chỉnh để đóng proof principal ban đầu. Cấu hình không bật UI/route quản trị tùy chọn phải vẫn giữ các trang/route cookie login và authorization tối thiểu cần cho code + PKCE; điều này có ca nghiệm thu riêng ở 00B.

| Dữ liệu | Quy tắc |
| --- | --- |
| `sub` | ID người dùng Serene ổn định; có trong access token và ngữ cảnh refresh |
| `ClaimTypes.NameIdentifier` | Ánh xạ bằng đúng ID đã xác minh; các API Serenity dùng ID nhận cùng danh tính |
| `Identity.Name`/username chuẩn | Lấy từ bản ghi người dùng hiện tại; không lấy username cũ trong token làm khóa tra quyền |
| `aud`/resource, issuer, loại token | Kiểm tra bằng cấu hình API và OpenIddict validation; không chấp nhận ID token ở business API |
| Scope và client binding | Scope cấp ban đầu thuộc client; refresh không mở rộng scope; token/code không chuyển sang client khác |
| Revision và session/family ID | Claim riêng của ứng dụng có tên không xung đột claim nội bộ OpenIddict; đối chiếu với trạng thái bền vững |
| Role/permission | Quyết định tại server bằng dịch vụ Serenity hiện tại; không dùng danh sách permission toàn cục trong JWT làm thẩm quyền |

Giá trị scope cho phép client tiếp cận một nhóm API; permission Serenity và điều kiện bản ghi quyết định người dùng được làm gì với dữ liệu cụ thể. Handler vẫn kiểm tra ownership, đơn vị/kho hoặc điều kiện tương đương mà nghiệp vụ thực sự yêu cầu. Một access token hợp lệ và scope đúng chưa đủ để sửa mọi bản ghi.

Khi sửa user-role, role-permission hoặc user-permission, transaction thay đổi quyền phải làm tăng generation/invalidate cache tương ứng. Proof phải làm nóng cả cache user và role trước khi thu hồi quyền, commit thay đổi rồi gọi lại bằng **cùng access token**. Kết quả phải phản ánh quyền mới; với danh tính vẫn hợp lệ nhưng thiếu quyền là `403`. Baseline không chấp nhận một TTL cache tùy ý làm bằng chứng quyền đã được thu hồi tức thời. Nếu tối ưu cache sau này, phải chỉ rõ cơ chế đồng bộ và thời điểm quan sát thay đổi, kể cả khi tăng số process.

## 4. Mật khẩu và khả năng nâng cấp membership

Nguồn Serene đã pin gọi SHA-512 trên mật khẩu ghép salt trong `UserHelper`; `UserRow` khai báo `PasswordHash` dài 86 và `PasswordSalt` dài 10. Đây là cơ chế legacy cần được hỗ trợ khi chuyển đổi, không phải thiết kế hashing mới của dự án. `UserPasswordValidator` còn có đường kiểm tra/cập nhật mật khẩu cache của directory, nên chỉ thay trang đăng nhập sẽ bỏ sót nơi ghi hash. [UserHelper](https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/serene/src/Serene.Web/Modules/Administration/User/UserHelper.cs), [UserRow](https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/serene/src/Serene.Web/Modules/Administration/User/UserRow.cs), [UserPasswordValidator](https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/serene/src/Serene.Web/Modules/Common/AppServices/UserPasswordValidator.cs).

Ứng dụng cung cấp một dịch vụ hash/verify thống nhất dựa trên `PasswordHasher<TUser>` của Microsoft, dùng loại người dùng phù hợp với Serene. Chỉ tái sử dụng hasher; không đưa toàn bộ hệ thống ASP.NET Core Identity vào thay membership. Hasher có API hash và verify riêng, trả kết quả để xử lý rehash khi cần. [Microsoft PasswordHasher&lt;TUser&gt;](https://learn.microsoft.com/en-us/dotnet/api/microsoft.aspnetcore.identity.passwordhasher-1?view=aspnetcore-10.0).

Các quy tắc triển khai của dự án:

- Phân biệt format legacy và format mới một cách tường minh. Verify hash mới bằng API của hasher, không áp dụng so sánh không phân biệt hoa thường của helper legacy lên chuỗi hash mới.
- Hash legacy chỉ được thay sau khi mật khẩu đã được xác minh hợp lệ. Ghi hash mới theo transaction; kiểm soát cập nhật đồng thời bằng cập nhật có điều kiện/CAS để rehash từ dữ liệu cũ không ghi đè một lần đổi/reset mật khẩu vừa xảy ra. Proof 01A kiểm tra tính đúng của hash/credential; việc ghi revision cùng thay đổi tài khoản và thu hồi token thuộc 01C.
- Kiểm tra chiều dài thực của format được pin và schema SQL. Nếu không đủ, migration mở rộng cột và metadata Row trước khi ghi format mới. Không đoán rằng độ dài 86 luôn đủ hoặc luôn thiếu; round-trip với SQL thật phải chứng minh không cắt dữ liệu.
- Mọi đường tạo/đổi mật khẩu phải dùng cùng dịch vụ: tạo user từ trang quản trị, tự đổi mật khẩu, reset, signup khi bật và cập nhật/import từ directory khi áp dụng. Dữ liệu legacy còn lại tiếp tục đọc được trong giai đoạn chuyển đổi.
- Rehash kỹ thuật của cùng mật khẩu không tự được coi là người dùng đổi mật khẩu. Đổi/reset mật khẩu thực sự làm tăng `SecurityRevision` và thu hồi các phiên theo phần 7.
- Giữ chính sách throttling, trạng thái tài khoản và bước thiết lập đang bật. Không thêm một endpoint nhận username/password để tránh luồng tương tác.

Profile proof SAPI-01A để trống đăng ký `IAccountSetupRequirement` ngoài test. Gate từ chối quyền đăng nhập khi requirement báo cần setup, kể cả với cookie cũ trên form đổi mật khẩu. Chỉ bật requirement thực tế trong increment có luồng hoàn tất setup với xác thực giới hạn. Kiểm thử từ login tới hoàn tất bước bắt buộc, chứng minh cookie đầy đủ, code, token và quyền API đều bị chặn trước khi hoàn tất, sau đó chứng minh người dùng có thể đăng nhập và lấy quyền theo policy.

Baseline triển khai không yêu cầu cấu hình directory. Nếu chưa bật directory hoặc signup, đường tương ứng phải bị đóng rõ và ghi điều kiện áp dụng trong bằng chứng; trước khi bật phải chạy các trường hợp liên quan. Đặc biệt, hành vi nguồn cho phép dùng mật khẩu directory đã cache khi truy cập directory lỗi không tự trở thành chính sách của API. Nếu bật tích hợp này, phải ghi rõ chính sách lỗi, xác minh khả năng vô hiệu hóa tài khoản và kiểm chứng theo chính sách đó.

## 5. Access token, refresh token và giới hạn thời gian

Các giá trị dưới đây là **chính sách dự án đã chọn**, phải cấu hình tường minh và kiểm chứng bằng đồng hồ kiểm soát được; không phải mặc định OpenIddict.

| Giới hạn | Baseline | Quy tắc |
| --- | --- | --- |
| Access token | 5 phút | Hạn dùng không vượt deadline tuyệt đối của phiên |
| Refresh idle timeout | 7 ngày | Tính từ lần cấp/rotation thành công gần nhất; việc gọi API thông thường không gia hạn |
| Hạn tuyệt đối | 30 ngày | Tính từ lần đăng nhập bằng mật khẩu. Tất cả family cấp từ lần đăng nhập đó dùng chung mốc này |
| Khoảng cho phép dùng lại refresh token | Tắt: `RefreshTokenReuseLeeway = null` | Token đã redeem không có cửa sổ được tái dùng |

Với `t0` là thời điểm server xác thực mật khẩu để bắt đầu chu kỳ đăng nhập và `t` là thời điểm phát hành thành công, deadline lưu bền vững là `absolute = t0 + 30 ngày`; hạn access là `min(t + 5 phút, absolute)`; hạn refresh là `min(t + 7 ngày, absolute)`. Cả token endpoint và API kiểm tra deadline. Refresh không được thay `t0`, clone family hoặc tạo một authorization mới chỉ để tránh hạn 30 ngày. Khi chạm idle/absolute timeout, client chuyển sang đăng nhập tương tác theo chính sách; cookie cũ không được âm thầm làm mới cùng chu kỳ bảo mật đã hết hạn.

Lần đăng nhập bằng mật khẩu ghi ID ngẫu nhiên và mốc tuyệt đối vào cookie được bảo vệ. Sliding renewal giữ cả hai giá trị. Authorization code mang cùng mốc đến token endpoint. Family mới lưu ID và deadline tuyệt đối của chu kỳ này, kể cả khi cấp qua một client khác hoặc ngay trước ngày 30. Idle của từng family tính từ lần cấp hoặc rotation, giới hạn bởi deadline chung. Khi chu kỳ chạm hạn tuyệt đối hoặc một family của cùng tài khoản và client hết idle, server yêu cầu nhập lại mật khẩu dù cookie vẫn hợp lệ. GET tương tác chuyển tới trang đăng nhập, yêu cầu im lặng hoặc POST consent cũ trả `login_required`, và code cấp trước hạn bị từ chối nếu được đổi sau hạn. Lần đăng nhập bằng mật khẩu tiếp theo mở chu kỳ mới.

### 5.1 Đối chiếu chính xác phiên bản refresh

Ở **OpenIddict 7.10.1**, `OpenIddictServerOptions.RefreshTokenReuseLeeway` mặc định là 30 giây. `IsReusableAsync` trong handler bảo vệ token trả `false` khi option là `null`; nếu có leeway, điều kiện nguồn cho phép tái dùng khi chưa có redemption date hoặc chưa vượt redemption date cộng leeway. Vì vậy, bật rolling refresh mà giữ mọi mặc định chưa chứng minh chính sách dùng một lần của dự án. [Options tại commit đã pin](https://github.com/openiddict/openiddict-core/blob/101aeb482264eed64c1b4b34bf8be11a50ff826b/src/OpenIddict.Server/OpenIddictServerOptions.cs), [ValidateTokenEntry và IsReusableAsync](https://github.com/openiddict/openiddict-core/blob/101aeb482264eed64c1b4b34bf8be11a50ff826b/src/OpenIddict.Server/OpenIddictServerHandlers.Protection.cs).

Handler `RedeemTokenEntry` còn xử lý tranh chấp lúc redeem, cố thu hồi authorization và chuỗi token khi phát hiện reuse/concurrency. Một số nhánh thu hồi ghi log khi lỗi hoặc khi thao tác không thành công. Do đó, cấu hình `null` và store mặc định là nền tảng cần thiết, chưa đủ để cam kết mọi chuỗi token đã bị chặn trong mọi lỗi SQL. Ứng dụng phải nối lớp bảo vệ phiên bền vững ở phần 7 vào nhánh replay/failure; vị trí extension handler được kiểm chứng trên phiên bản đã pin, không sửa hoặc bỏ qua kiểm tra giao thức tích hợp. [RedeemTokenEntry](https://github.com/openiddict/openiddict-core/blob/101aeb482264eed64c1b4b34bf8be11a50ff826b/src/OpenIddict.Server/OpenIddictServerHandlers.cs).

SAPI-01B tạo một family khi đổi authorization code. Mỗi refresh token mang generation của family tại lúc cấp. Trước `RedeemTokenEntry`, SQL chỉ tiến generation khi token khớp generation hiện tại và family còn hạn. Cập nhật đó, redeem và ghi token kế tiếp dùng cùng connection và transaction của `AuthDbContext`. Handler commit chạy sau khi OpenIddict đã tạo token và trước khi gửi HTTP response. Validation nhận replay qua generation đã commit và ghi dấu chặn trong thao tác SQL riêng trước khi gọi cleanup của OpenIddict. Khi hai request đã qua validation, request đến sau tại bước cập nhật có điều kiện cũng thực hiện kiểm tra này. API kiểm tra cả token entry, grant entry và family trên SQL, kể cả khi host khác vừa commit thu hồi. Xem [kiểm chứng SAPI-01B](../evidence/SAPI-01B/closeout.md).

### 5.2 Đồng thời, nhiều tab và mất phản hồi

Client duy trì **single-flight refresh**: các request cùng cần token mới chờ một thao tác refresh, rồi dùng bộ token thay thế đã được cập nhật nguyên tử. Các tab dùng chung trạng thái đăng nhập phải phối hợp bằng cơ chế khóa/thông báo của trình duyệt đã kiểm chứng. Nếu mỗi tab có family độc lập, không chia sẻ refresh token giữa chúng. Client .NET áp dụng cùng quy tắc trong quá trình chạy và không để hai instance dùng chung một refresh token mà không có phối hợp.

Chính sách lỗi có chủ đích:

- Khi hai request cố dùng cùng refresh token, không được để hai nhánh hậu duệ vẫn dùng được. Request thắng có thể đã nhận response trước khi server phát hiện request còn lại; sau khi replay được xác định, family đó phải bị chặn bền vững, kể cả token của response vừa trả về.
- Client không tự retry refresh sau timeout, mất kết nối hoặc mất ACK khi không biết server đã redeem hay chưa. Client xóa khả năng sử dụng bộ token không chắc chắn và yêu cầu đăng nhập lại. Không coi timeout là bằng chứng server chưa thay đổi dữ liệu.
- Khi người dùng đăng nhập lại sau một kết quả refresh không rõ, server đóng family cũ gắn với luồng đó nếu nhận diện được. Mất kết nối đơn thuần chưa phải bằng chứng family cũ đã được server thu hồi; giới hạn idle/absolute và các cơ chế phát hiện replay vẫn áp dụng.
- Không bật lại leeway để chữa race ở client mà không thay đặc tả và chạy lại các ca đồng thời. Nếu sau này chọn hỗ trợ idempotent refresh, phải thiết kế riêng khả năng bảo vệ/kết buộc response, giới hạn lưu trữ và chính sách replay; baseline chưa có chức năng đó.

Refresh chỉ thành công nếu client binding, scope, trạng thái token/grant, trạng thái user, revision, family và thời hạn cùng hợp lệ. Phản hồi `invalid_grant`/lỗi giao thức tương ứng dẫn tới đăng nhập lại; lỗi hạ tầng tạm thời không được biến thành cấp token bằng trạng thái cache cũ. Bảo vệ refresh token và giới hạn scope dựa trên [RFC 9700, phần 4.14](https://datatracker.ietf.org/doc/html/rfc9700#section-4.14).

## 6. Validation ở API và khóa bền vững

Baseline giữ access token JWT được ký và mã hóa theo OpenIddict. Client đối xử với token như chuỗi không trong suốt; không cần giải mã payload để gọi API. Vì server và API cùng host, validation dùng `UseLocalServer()` để nhận cấu hình/khóa của server, kết hợp host ASP.NET Core và scheme bearer riêng. Không mặc định đổi toàn bộ hệ thống xác thực sang bearer vì UI vẫn dùng cookie. [Token formats](https://documentation.openiddict.com/configuration/token-formats.html), [Token validation trong cùng ứng dụng](https://documentation.openiddict.com/guides/getting-started/implementing-token-validation-in-your-apis).

Bật **token entry validation** và **authorization entry validation** ở API. Theo tài liệu OpenIddict, các kiểm tra trạng thái này không được bật mặc định vì chi phí truy cập store; validation cùng host có thể đọc trực tiếp database. Bật các cờ này cùng lớp bảo vệ revision/family là lựa chọn bảo mật của dự án; phải đo độ trễ và tính khả dụng tương ứng. Không dùng thời hạn access 5 phút để thay lời hứa thu hồi ở request kế tiếp. [Token storage](https://documentation.openiddict.com/configuration/token-storage.html), [Authorization storage](https://documentation.openiddict.com/configuration/authorization-storage.html).

Mỗi request API đi qua các bước: xác thực token và issuer/audience/type; kiểm tra entry/grant; đối chiếu trạng thái user/revision/family/deadline; dựng principal Serenity hiện tại; kiểm tra scope, permission và điều kiện bản ghi. Thứ tự cụ thể phải tương thích pipeline và bảo đảm không chạy handler nghiệp vụ trước các kiểm tra bắt buộc.

Khóa signing/encryption production phải được lưu và bảo vệ bền vững; không dùng khóa ephemeral hoặc chỉ tồn tại trong container. Key ring Data Protection bảo vệ cookie là cấu hình riêng, cũng phải bền vững. Kế hoạch rollover giữ khóa cũ đủ thời gian xác minh/giải mã token còn hợp lệ, rồi loại bỏ theo chính sách; restart và restore không tự vô hiệu hóa hoặc kéo dài phiên. Xem [vận hành và nâng cấp](../operations/deployment-and-upgrades.md) và [OpenIddict encryption/signing credentials](https://documentation.openiddict.com/configuration/encryption-and-signing-credentials.html).

## 7. Thu hồi bền vững và tích hợp vòng đời tài khoản

### 7.1 Mô hình dữ liệu bảo vệ của ứng dụng

Ứng dụng cần trạng thái bảo mật bền vững bên cạnh store giao thức. `SAPI-01B` tự triển khai guard của session/family và đường chặn replay, kể cả khi thu hồi OpenIddict thất bại; increment này không chờ `SAPI-01C` mới có bảo vệ replay. `SAPI-01C` mở rộng cơ chế đó sang revision tài khoản, các thao tác bảo mật tài khoản và API quản lý phiên:

- Bản ghi theo user lưu `SecurityRevision` và trạng thái cần thiết để chặn người dùng đã vô hiệu hóa/xóa. Claim revision của token phải trùng revision có thẩm quyền.
- Bản ghi phiên/family có ID khó đoán, chủ sở hữu `sub`, client, thời điểm tạo, deadline tuyệt đối và trạng thái đã thu hồi. Không lưu refresh token thô vào bảng tùy biến.
- Công việc thu hồi token/grant còn thiếu được ghi bền vững, có khóa idempotency, số lần thử và trạng thái để retry; log đơn thuần không phải hàng đợi bền vững.

Đổi/reset mật khẩu, vô hiệu hóa, xóa tài khoản hoặc đăng xuất toàn bộ phải ghi thay đổi tài khoản và revision/trạng thái chặn **trong cùng transaction SQL của dữ liệu tài khoản**. Khi transaction không commit, cả thay đổi tài khoản lẫn revision phải rollback. Nếu xóa cứng user, phải bảo đảm việc không tìm thấy user vẫn bị từ chối và giữ đủ thông tin xử lý thu hồi; không diễn giải bản ghi bảo vệ bị thiếu thành trạng thái hợp lệ.

SAPI-02C dùng vô hiệu hóa cho tài khoản còn sở hữu Warehouse. Khóa ngoại từ Warehouse từ chối xóa cứng trong khi tài khoản còn được tham chiếu. Vô hiệu hóa thu hồi phiên qua revision và hàng đợi hiện có, đồng thời giữ phạm vi đọc của Warehouse. [Quy trình vận hành](../operations/bootstrap.md#vô-hiệu-hóa-hoặc-xóa-tài-khoản-có-warehouse)

Sau commit, bulk revocation bằng OpenIddict có thể được xử lý/retry riêng. Trong thời gian cleanup pending hoặc lỗi, lớp bảo vệ đã commit vẫn chặn token cũ ở access và refresh. Nếu không ghi được trạng thái chặn, thao tác bảo mật không được trả thành công như thể đã hoàn tất. Nếu không đọc được thẩm quyền trạng thái, request phụ thuộc vào nó bị dừng với lỗi khả dụng `503`; không cho phép vì cache hết hạn hoặc vì chữ ký token vẫn đúng.

`AuthDbContext` EF Core và Serenity `IUnitOfWork` không tự dùng chung transaction. Cùng chuỗi kết nối hoặc cùng SQL Server cũng không chứng minh atomicity. Thiết kế baseline đặt revision và dấu chặn bắt buộc vào transaction tài khoản, dùng công việc bền vững cho phần store OpenIddict. Nếu triển khai chọn chia sẻ một transaction, phải thể hiện rõ cùng connection/transaction, cách enlist, lifecycle và thử lỗi giữa từng bước; không chỉ dựa vào đăng ký DI.

### 7.2 Những hành vi nguồn Serenity cần bù bằng mã ứng dụng

| Nguồn đã đối chiếu | Hệ quả cho thiết kế |
| --- | --- |
| `AccountSessionManager.End` kết thúc một session nhưng không gọi token revoker | API thu hồi một family và UI tương ứng phải nối trực tiếp tới guard/thu hồi token; không chỉ gọi `End` |
| `EndAll` gọi `IAccountTokenRevoker.RevokeAll` trừ lý do `Replaced` | Cung cấp bridge ứng dụng; kiểm chứng mọi lý do và không suy ra `exceptSessionId` bảo vệ token tương ứng |
| `AccountEventPublisher` có thể dispatch sau `OnCommit` và bắt lỗi handler | Event chỉ kích hoạt việc bổ sung/retry; trạng thái chặn bắt buộc phải đã được ghi trong transaction thay đổi tài khoản |
| `AccountSessionCookieValidator` ghi log rồi tiếp tục khi store lỗi | Không dùng validator này làm lớp bảo vệ duy nhất cho API hoặc cấp/refresh token |

Nguồn: [AccountSessionManager](https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/common-features/src/extensions/Modules/AccountSessions/AccountSessionManager.cs), [AccountEventPublisher](https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/common-features/src/extensions/Modules/AccountEvents/AccountEventPublisher.cs), [AccountSessionCookieValidator](https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/common-features/src/extensions/Modules/AccountSessions/AccountSessionCookieValidator.cs).

Các interface session có trong nguồn không đồng nghĩa dự án đã có persistent store hoặc module Pro được cấp phép/cài đặt. Store cần thiết và bridge `IAccountTokenRevoker` thuộc phần phải triển khai, kiểm chứng bằng SQL thật; không thêm dependency Pro ngầm. Cookie UI và bearer API cùng tôn trọng trạng thái tài khoản, nhưng có pipeline khác nhau và phải có bằng chứng cho cả hai.

### 7.3 Phạm vi từng thao tác

| Thao tác | Trạng thái bền vững bắt buộc | Hành vi quan sát được |
| --- | --- | --- |
| Thu hồi phiên hiện tại hoặc một phiên được chọn | Đánh dấu family đúng chủ sở hữu đã thu hồi | Access/refresh của family bị từ chối; family khác vẫn hoạt động nếu chính sách không yêu cầu thu hồi rộng hơn |
| Đăng xuất tất cả | Tăng revision và/hoặc chặn mọi family; chấm dứt cookie session theo tích hợp | Bao gồm phiên đang gọi; các token trước commit không mở phiên mới |
| Đổi/reset mật khẩu thực sự | Ghi mật khẩu mới và tăng revision trong cùng transaction | Mật khẩu cũ, access/refresh cũ và cookie cũ không tiếp tục cấp quyền |
| Vô hiệu hóa/xóa user | Commit trạng thái user cùng revision/dấu chặn | Không login, authorize, refresh hay gọi API; kích hoạt lại không làm token cũ sống lại |
| Sửa role/permission | Commit quyền và cơ chế invalidation/generation cache | Cùng token phản ánh permission mới; kiểm tra bản ghi vẫn chạy |
| Phát hiện refresh replay | Chặn family bền vững và lên lịch cleanup token/grant | Hậu duệ của family bị chặn dù một thao tác bulk revoke gặp lỗi |
| Rehash legacy cùng mật khẩu | Chuyển format có kiểm soát đồng thời | Không ghi đè mật khẩu mới, không tự tạo phiên hoặc tăng quyền |

OpenIddict authorization có thể biểu diễn consent hoặc chuỗi token; nó không mặc nhiên tương ứng một thiết bị. Mô hình ứng dụng giữ session/family riêng và mapping tới token/grant. Không chia sẻ một grant xuyên các family nếu cách thu hồi grant đó làm sai tiêu chí thu hồi một phiên. Việc thu hồi vì replay có thể ảnh hưởng mọi token cùng authorization; phạm vi này phải được chứng minh trong `SAPI-01C`, không suy luận từ tên “session”. [Authorization storage](https://documentation.openiddict.com/configuration/authorization-storage.html).

Các API quản lý phiên thống nhất với [hợp đồng API](../contracts/api-contract.md): `GET /api/v1/sessions`, `POST /api/v1/sessions/revoke` và `POST /api/v1/sessions/revoke-all`. `SessionId` là ID opaque của ứng dụng, không phải token hoặc authorization ID OpenIddict. Caller chỉ quản lý phiên của `sub` hiện tại; target không tồn tại/không thuộc caller có phản hồi không tiết lộ chủ sở hữu. Thu hồi lại phiên của mình là idempotent. Baseline `revoke-all` bao gồm phiên hiện tại; không có tùy chọn giữ phiên hiện tại ngầm định.

Trong host proof, API quản lý family còn đăng xuất UI quản lý lần nhập credential của trình duyệt. Tất cả family đã cấp từ lần đăng nhập trình duyệt đó bị thu hồi cùng bản ghi cookie khi submit form logout. Cookie của lần đăng nhập khác tiếp tục hoạt động nếu revision tài khoản còn hợp lệ. Thu hồi một family buộc lần đăng nhập trình duyệt đã cấp family đó xác thực lại khi xin code hoặc đổi code cho cùng client. Các client khác trên cookie giữ phiên hiện tại của chúng.

Mốc tuyệt đối 30 ngày của lần đăng nhập tương tác áp dụng cho code, family, hành động dùng cookie và sliding renewal. Cổng kiểm tra cookie đối chiếu hạn trong ticket đã ký và bản ghi SQL. Sau mốc này, người dùng cần nhập lại credentials để thực hiện hành động dùng cookie hoặc xin code mới. Idle của token family vẫn được xét riêng theo client.

Hai hàng đợi dùng chung mốc revision để giữ phạm vi cleanup. `dbo.AccountTokenRevocations` được ghi cùng thay đổi user. Worker đánh dấu các family thuộc revision cũ hơn trong `auth.TokenFamilies` rồi xác nhận bàn giao. Các family chờ cleanup lưu số lần thử và dấu hoàn tất riêng cho các thao tác trên OpenIddict. Chức năng cấp lại phiên dùng revision đã đọc lúc xác thực credential.

Đăng xuất client bao gồm thu hồi family ở server khi kết nối được và xóa trạng thái token ở client. Xóa token cục bộ khi offline không chứng minh server đã thu hồi. Cookie SSO và family client là hai phạm vi cần được xử lý rõ; logout UI Serene không được tuyên bố đã thu hồi bearer nếu chưa chạy bridge. Chi tiết callback/logout ở [hợp đồng client](../contracts/client-integration.md).

### 7.4 Race giữa thu hồi và request đang chạy

Cam kết tối thiểu là mọi lần kiểm tra trạng thái bắt đầu sau commit thu hồi phải thấy trạng thái mới. Request đã được cho phép trước commit có thể đang chạy; không hứa thu hồi ngược một response đã trả. Với thao tác ghi nghiệp vụ, thiết kế cần kiểm tra lại revision/family tại ranh giới transaction và chọn cơ chế khóa/điểm tuần tự hóa để tránh kiểm tra trước rồi commit quyền ghi cũ sau thu hồi. Proof phải ghi rõ thứ tự lock, điều kiện race và kết quả quan sát; chỉ thêm một lần đọc ngoài transaction không loại bỏ race.

Trong SAPI-03A, Create, Update và Delete yêu cầu cả `warehouse.read` và `warehouse.write`, rồi kiểm tra permission riêng của từng thao tác. Sau kiểm tra bearer và permission, guard đọc revision của user còn hoạt động, sau đó đọc family gắn với subject và revision của bearer. Hai truy vấn giữ khóa đọc SQL Server bằng `HOLDLOCK` trong chính `IUnitOfWork` của Serenity. Cả hai bảng thẩm quyền và bảng Warehouse thuộc cùng database Default. Guard kiểm tra lại thời hạn access token và family sau khi lấy khóa. Handler chỉ bắt đầu ghi sau khi guard thành công.

Nếu revoke đã commit trước khi guard lấy khóa liên quan, request ghi đang chạy nhận `401` với Bearer `invalid_token` và giao dịch không ghi Warehouse. Nếu guard giữ khóa liên quan trước và xác nhận quyền còn hiệu lực, thao tác revoke cần chờ giao dịch ghi kết thúc. Thứ tự theo commit SQL. Phản hồi HTTP của thao tác ghi đã commit có thể đến sau khi revoke hoàn tất. `ACC-REVOKE-012` kiểm chứng cả revoke từng family và revoke-all tại [acceptance matrix](../verification/acceptance-matrix.md).

Thứ tự commit này áp dụng cho thu hồi family và thay đổi revision tài khoản. Thay đổi quyền trực tiếp hoặc qua role cập nhật `PermissionGeneration`. Request bắt đầu sau commit đánh giá bộ quyền mới. Request đang chạy dùng snapshot quyền của chính request đó.

Đối với refresh, xác nhận revision/family và tiêu thụ refresh token phải có cơ chế chống tranh chấp được chứng minh. Khi account revision đổi trong lúc phát hành, token sinh ra với revision cũ phải bị chặn ở lần dùng tiếp theo; server không được đánh dấu lại revision mới cho principal cũ để làm nó hợp lệ. Nếu chưa chứng minh được yêu cầu này bằng handler mở rộng và store chính thức, `SAPI-01B/01C` còn blocker kỹ thuật và chưa đủ điều kiện đi tiếp tới nghiệm thu bảo mật.

## 8. Cookie, CSRF, CORS và phân loại lỗi

Serenity có filter bỏ antiforgery khi header `Authorization` bắt đầu bằng `Bearer ` **và header Cookie rỗng**. Nguồn cũng có header cấu hình bỏ kiểm tra, mặc định `X-CSRF-SKIP: true`. Vì vậy, “có bearer” chưa đủ mô tả hành vi hiện tại; một request cùng bearer và cookie có thể đi qua nhánh khác. [AutoValidateAntiforgeryIgnoreBearerFilter](https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/web/Mvc/Antiforgery/AutoValidateAntiforgeryIgnoreBearerFilter.cs), [AntiforgeryFilterOptions](https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/web/Mvc/Antiforgery/AntiforgeryFilterOptions.cs).

Thiết kế của dự án áp dụng kiểm soát theo route: business API chỉ nhận bearer bằng scheme tường minh, không sử dụng cookie để nâng quyền; các hành động xác thực/quản trị dùng cookie giữ antiforgery. Tắt đường bỏ CSRF bằng header cấu hình dùng chung và kiểm thử cả header `X-CSRF-SKIP` do client tự gửi. Ngoại lệ antiforgery cho endpoint giao thức/bearer chỉ được đặt ở phạm vi đã phân loại rõ; không tắt bảo vệ toàn host. Client web gọi API với chế độ không gửi cookie theo hợp đồng client.

Cấu hình Development proof cho phép origin `http://127.0.0.1:4173` trên các route token, Warehouse, `/me` và phiên có policy CORS. Các API bearer công bố `WWW-Authenticate` và `Retry-After` qua CORS cho origin này. Browser gọi API với cookie credentials tắt. Server vẫn kiểm tra bearer, scope và quyền đối với request từ mọi client. [Kiểm chứng SAPI-02A](../evidence/SAPI-02A/closeout.md)

| Tình huống | Kết quả bắt buộc |
| --- | --- |
| Không có bearer hợp lệ, sai issuer/audience/type, token hết hạn/đã thu hồi, user không còn hợp lệ | `401` ở business API; không redirect HTML tới trang đăng nhập |
| Danh tính còn hợp lệ nhưng thiếu scope/permission | `403` ở business API; không refresh vô hạn để sửa lỗi quyền |
| Không thể đọc trạng thái bảo mật có thẩm quyền | Dừng xử lý với `503` và mã lỗi hạ tầng theo hợp đồng; không gán nhầm thành “token sai” |
| Token endpoint nhận refresh hết hạn/replay | Lỗi giao thức OAuth phù hợp, thường `invalid_grant`; không ép envelope lỗi business API lên giao thức |
| CSRF không hợp lệ trên hành động cookie | Từ chối trước tác dụng phụ; status/envelope theo contract route, không cho header skip vượt qua |

Không log access/refresh token, authorization code, verifier, mật khẩu, salt/hash hay nội dung cookie. Audit giữ correlation ID, loại sự kiện, định danh đã tối thiểu hóa và kết quả; dữ liệu lỗi hạ tầng đủ để phân biệt “đã chặn, cleanup pending” với “chưa commit”. Chính sách log chi tiết và khôi phục nằm trong tài liệu vận hành.

## 9. Điều kiện hoàn thành và điểm phải chứng minh

Các điểm dưới đây là việc triển khai/kiểm chứng đã nằm trong phạm vi, không phải yêu cầu xin lại quyết định kiến trúc:

| Increment | Bằng chứng chính |
| --- | --- |
| `SAPI-00A` | Restore/build pin thực và migration database ứng dụng/membership có thể tái lập; chưa yêu cầu auth-store lifecycle |
| `SAPI-00B` | Migration/store OpenIddict tối thiểu; cookie login + code/PKCE vẫn hoạt động khi UI/route quản trị tùy chọn tắt; principal từ `sub` gọi Warehouse List; đổi tên được kiểm bằng code grant mới |
| `SAPI-00C` | Web/.NET probe độc lập gọi List/Retrieve và nhận lỗi/protocol đúng; không phụ thuộc cookie quản trị hoặc assembly server; chưa yêu cầu refresh robust hoặc hai client đầy đủ |
| `SAPI-01A` | Hash legacy/new, mọi đường ghi mật khẩu đang bật, CAS rehash không đè reset, policy sign-in/account setup thật sự được gọi; revision account thuộc 01C |
| `SAPI-01B` | Rotation, leeway tắt, idle/absolute cap, cùng token đồng thời, lost ACK, guard family chặn replay ngay cả khi revoke thư viện lỗi, restart với store/khóa bền vững |
| `SAPI-01C` | Thu hồi một/toàn bộ phiên, đổi mật khẩu, deactivate/delete và lỗi cleanup; transaction revision/account guard có bằng chứng, chưa yêu cầu Warehouse write |
| `SAPI-02A` | Scheme, trạng thái lỗi, cookie/bearer/CSRF/header skip và CORS qua HTTP thật |
| `SAPI-02B/02C` | 02B kiểm converter/assignment và payload SDK qua fixture; 02C kiểm paging/lookup/giới hạn theo contract |
| `SAPI-03A/03B` | 03A kiểm SQL sparse update và Warehouse write chạy đua với revoke; 03B kiểm toàn bộ luồng trên hai client |
| `SAPI-04A/04B` | 04A kiểm khôi phục/rollover/restart; 04B bắt buộc có target upgrade thật và bằng chứng tương ứng; proof drift contract không thay thế upgrade |

Ma trận nghiệm thu là hợp đồng kiểm chứng; [quy tắc bằng chứng](../verification/evidence-policy.md) quyết định khi nào được đổi trạng thái. Nếu chưa có target upgrade thực, giữ ca upgrade là `NOT_VERIFIED` hoặc ghi `BLOCKED` với nguyên nhân; không đóng 04B từ kết quả thử drift có kiểm soát. Việc hoàn thành tài liệu hoặc đạt proof phát triển không tự cho phép triển khai production.

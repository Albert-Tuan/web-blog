# Identity & Access · TV1

Tài liệu mô tả hợp đồng P1–P5 và hành vi của nhánh tích hợp. Kết quả kiểm thử theo từng SHA nằm trong [báo cáo QA](../qa/). Việc có endpoint hoặc migration trong source chưa chứng minh khả năng triển khai trên dữ liệu thật.

## Đường đi của request

| Thành phần | Trách nhiệm đã triển khai |
|---|---|
| IdentityModule | Đăng ký dịch vụ, policy AdminOnly, mail sender và cấu hình Google. Program.cs điều phối middleware, CLI và controller. |
| EmailVerificationService | Quản lý hạn xác minh, thời gian chờ gửi lại, thu hồi mã cũ và cập nhật tài khoản trong giao dịch. |
| SessionService | Tạo phiên trong AuthSessions, thu hồi phiên hiện tại hoặc toàn bộ phiên của đúng user. |
| SessionValidator | Đọc phiên, tài khoản và vai trò từ SQLite. SessionCookieEvents dựng lại principal cho mỗi request. |
| CurrentActor | Cung cấp ID, tên công khai và quyền Admin từ principal cho các module khác. |
| AdminAccountService | Kiểm tra người gọi, Version, quyền tự thao tác và Admin cuối khi khóa, đổi quyền hoặc xóa mềm. AdminWrites phụ trách tạo Admin, sửa hồ sơ và reset mật khẩu. |
| WriteTransaction | Mỗi lần thử dùng scope và DbContext riêng. Giành quyền ghi SQLite trước khi đọc các điều kiện cần nhất quán. |
| GoogleAccountService | Đăng nhập theo liên kết provider và subject, liên kết hoặc gỡ Google, đặt mật khẩu lần đầu và thu hồi phiên trong giao dịch. |

## Luồng sử dụng

1. **Đăng ký** trả 202. Người dùng mở thư và xác minh ở SPA. Sau khi API xác nhận thành công, người dùng đăng nhập để nhận phiên. Nếu thư lỗi sau commit, dùng gửi lại.
2. **Đăng nhập** kiểm tra trạng thái tài khoản và vai trò. SPA lấy thông tin hiện tại qua `GET /api/auth/me`. Logout kết thúc phiên đang dùng. Đổi mật khẩu thành công kết thúc mọi phiên của tài khoản.
3. **Quản trị** đọc phiên bản mới nhất từ chi tiết, gửi thao tác có Version rồi tải lại khi gặp 409. Admin mới phải xác minh email. Mở khóa không khôi phục phiên cũ.
4. **Google** đi qua challenge, callback và complete. Tài khoản local trùng email phải đăng nhập local và liên kết rõ ràng. Tài khoản chỉ dùng Google cần xác minh lại qua Google trước khi đặt mật khẩu đầu tiên.

Xem [endpoint và DTO](api-contract.md), [phiên và quyền](session-rbac.md), [schema](schema.md), [nâng cấp DB](migration-handoff.md) và [cách kiểm thử](test-plan.md).

## Cấu hình

Dùng cấu hình ASP.NET Core. Dấu `__` phân cấp khóa môi trường. Chỉ cấp giá trị nhạy cảm qua nguồn cấu hình riêng của môi trường. Không ghi chúng vào repo hay log.

| Khóa | Phạm vi |
|---|---|
| DOTNET_ENVIRONMENT hoặc ASPNETCORE_ENVIRONMENT | Chọn Development, Testing hoặc Production. Nếu đặt cả hai, dùng cùng giá trị. |
| ConnectionStrings__BlogDatabase | Kết nối SQLite. Mỗi fixture dùng file tạm riêng. |
| ASPNETCORE_URLS, Cors__AllowedOrigins__0 | Địa chỉ lắng nghe và origin SPA nếu gọi khác origin. |
| Auth__RequestsPerMinute | Hạn mức của policy auth theo IP, mặc định 30 mỗi phút. |
| IdentityMail__PublicOrigin | Origin tạo liên kết xác minh, cũng được ưu tiên cho chuyển hướng về SPA. GoogleAuth__SiteOrigin là lựa chọn tiếp theo của GoogleAuthController. |
| BootstrapAdmin__Email, BootstrapAdmin__Password, BootstrapAdmin__DisplayName | Hai khóa đầu bắt buộc cho CLI bootstrap. Tên hiển thị tùy chọn. |
| Authentication__Google__ClientId, Authentication__Google__ClientSecret | Cần cả hai để bật Google. Thiếu cấu hình thì config trả enabled=false và start trả 503. |
| TestingMail__OutboxDir, GoogleAuth__TestAuthority | Chỉ dùng trong Testing. Thư mục outbox tạm riêng và địa chỉ provider giả lập. |

- **Development** dùng SecurePolicy.SameAsRequest. Không tự kích hoạt outbox Testing.
- **Testing** dùng SameAsRequest, cho phép outbox khi có thư mục và cho phép `--task ensure-created`. P11Host thay sender bằng fake trong bộ nhớ.
- **Production** yêu cầu HTTPS cho cookie. Outbox Testing không hoạt động. Khi chưa có IMailSender thích hợp, IdentityModule dùng UnconfiguredMailSender. TV3 phải tích hợp vận chuyển thư và cấu hình triển khai trước nghiệm thu mail thật.

## Ranh giới tích hợp

TV1 sở hữu nghiệp vụ tài khoản và backfill SearchText. TV3 sở hữu migration, snapshot, cấu hình hạ tầng và mail. TV2 dùng AuthorId để kiểm ownership và chụp DisplayName tại thời điểm tạo bài. Đổi tên không viết lại bài cũ.

**Nâng cấp F0** — Batch 02 giữ EmailConfirmed=false. Tài khoản cũ phải xác minh trước khi đăng nhập (QA-01). QA-02 còn mở vì SearchText chưa rỗng trước backfill. QA-04 cần TV2/TV3 xử lý tên tác giả lịch sử có email. Xem [bằng chứng 04B](../qa/tv1-reliability-04b.md) và [hợp đồng chung](../contract/README.md).

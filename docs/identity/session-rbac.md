# Phiên & phân quyền (RBAC)

API dùng cookie và phiên trong SQLite. SessionCookieEvents dựng lại principal từ trạng thái DB. CurrentActor và policy AdminOnly dùng principal này. Ma trận dưới đây mô tả quyền nghiệp vụ. Trạng thái đăng nhập do server quyết định.

## Ma trận quyền

`Guest` không có phiên. `User` = role User. `Admin` = role Admin. Premium thuộc TV3 (`IPremiumReader`), không phải role trong hệ thống này.

| Trạng thái tài khoản | API member | API admin | UI | Server kiểm | HTTP | Phiên |
|---|---|---|---|---|---|---|
| Guest | Từ chối | Từ chối | Chuyển `/login` | cookie thiếu/không hợp lệ | 401 | – |
| User, đã xác nhận, hoạt động | Cho | Từ chối | Vào `/account`, 403 ở admin | role từ DB | 200/403 | hợp lệ |
| User, **chờ xác nhận** | Từ chối tính năng cần xác nhận | Từ chối | Thông báo kiểm tra hộp thư | `EmailConfirmed` | **403 `email_unconfirmed`** khi login | chưa cấp |
| User, **bị khóa** (`IsActive=false`) | Từ chối | Từ chối | Login báo tài khoản không dùng được | `IsActive` | **401** | bị thu hồi |
| User, **đã xóa mềm** | Từ chối | Từ chối | Không login lại được cùng email | `DeletedAt` | **401** | bị thu hồi |
| Phiên **hết hạn** | Từ chối | Từ chối | Login lại | `ExpiresAt` | **401** | bị xóa |
| Admin, hoạt động, đã xác nhận | Cho | Cho | Quản trị | role Admin | 200 | hợp lệ |

Phân biệt: **User thiếu quyền** = 403 `forbidden` (có phiên, sai role); **tài khoản hết hiệu lực** = 401 `session_invalid` (không còn phiên hợp lệ, phải đăng nhập lại). Đăng nhập thất bại dùng 401 `invalid_credentials` chung cho sai mật khẩu, email không tồn tại, tài khoản khóa hoặc đã xóa; chỉ trả 403 `email_unconfirmed` khi mật khẩu đúng và tài khoản còn hoạt động, chưa xóa (chi tiết precedence ở [api-contract.md](api-contract.md#đăng-nhập-và-lỗi-xác-thực-d19)). 409 chỉ cho xung đột dữ liệu (version, Admin cuối cùng), không cho quyền.

Role hệ thống cố định: `1 User`, `2 Admin`; không có UI tạo role tùy ý trong v1.

## Sequence: đăng nhập và xác minh request sau

```mermaid
sequenceDiagram
    participant B as Browser
    participant A as API AuthController
    participant S as SessionCookieEvents
    participant D as SQLite
    B->>A: POST /api/auth/login {email, password}
      A->>D: tìm user theo NormalizedEmail (Trim + ToUpperInvariant)
    A->>A: xác minh hash (dummy nếu không có); sai → 401 invalid_credentials
    A->>A: mật khẩu đúng → kiểm DeletedAt/IsActive (401 invalid_credentials), rồi EmailConfirmed (403 email_unconfirmed)
    alt hợp lệ
        A->>D: xóa phiên hết hạn/phiên cũ của request này, thêm AuthSession(8h)
        A-->>B: 200 CurrentUser + Set-Cookie WebBlog.Auth
    end
    B->>S: Request tiếp theo (cookie)
    S->>D: đối chiếu phiên, chủ, hạn, IsActive, DeletedAt và đọc role, EmailConfirmed
    alt không hợp lệ
        S-->>B: RejectPrincipal + SignOut → 401
    else hợp lệ
        S->>S: dựng lại principal (NameIdentifier=id, Name=DisplayName, Role=role.Code)
        S-->>B: tiếp tục controller
    end
```

Login mật khẩu yêu cầu email đã xác minh. SessionValidator kiểm chủ phiên, ExpiresAt > now, IsActive và DeletedAt null. EmailConfirmed tham gia phân giải quyền Admin, không phải điều kiện WHERE chung của truy vấn phiên. Chỉ hai mã User và Admin được nhận diện. User giữ claim User khi hoạt động. Admin chưa xác minh không nhận claim Admin và không chuyển thành User. Tên công khai lấy từ DB. Không gia hạn phiên khi đọc.

Cookie: `WebBlog.Auth` HttpOnly, SameSite Strict, 8 giờ, không sliding, Secure tùy môi trường; `WebBlog.Csrf` đi kèm antiforgery. `session_id` nằm trong cookie mã hóa, không trả JSON.

## Bảng thao tác → tác động

| Thao tác | Phiên hiện tại | Phiên khác của đối tượng | Token xác minh | Cache React | HTTP | UI sau xử lý |
|---|---|---|---|---|---|---|
| Logout thường | Xóa phiên đang dùng | Giữ | Giữ | Xóa user | 204 | Về `/login`; gọi lại an toàn |
| Khóa (`active=false`) | Thu hồi mọi phiên | Thu hồi | Thu hồi | Lần refresh → 401 | 200 (Admin) | Người bị khóa phải login lại |
| Mở khóa | Không | Không phục hồi | Không | – | 200 | Vẫn phải đăng nhập |
| Nâng/hạ role | Thu hồi mọi phiên | Thu hồi | Giữ | Lần refresh lấy role mới | 200 | Đăng nhập lại để nhận quyền mới |
| Xóa mềm | Thu hồi mọi phiên | Thu hồi | Thu hồi | 401 | 204 | Không đăng nhập được nữa |
| Đổi mật khẩu hoặc đặt lần đầu | Thu hồi và xóa cookie | Thu hồi | Không có bước thu hồi mã email riêng | Xóa | 204 | Đăng nhập lại |
| Reset mật khẩu Admin khác | Giữ phiên người gọi | Thu hồi mọi phiên đích | Không có bước thu hồi mã email riêng | Đích nhận 401 | 204 khi gửi thành công, 200 kèm cảnh báo khi chỉ gửi thông báo thất bại | Đích đăng nhập lại |

Thay đổi user và thu hồi phiên cùng transaction. Thông báo reset được gửi sau commit. Khi passwordChanged=true và notificationSent=false, không gửi lại thao tác reset. Chỉ báo cho người quản trị rằng thông báo chưa gửi được. React cache không bao giờ cấp quyền: `AuthProvider` chỉ `applyUser` khi API trả 200; 401 → anonymous, lỗi mạng → `error`.

Khi hai request setup đã được xác thực cùng lúc, chỉ một thay đổi được commit. Request đi sau khi phiên đã bị thu hồi nhận 401 session_invalid. Xem [phân loại HTTP](api-contract.md).

### Giao dịch quản trị và quyền hiện hành

- `Modules/Identity/WriteTransaction.cs`: sở hữu transaction cho từng lượt thử trên **scope và DbContext riêng** (`IServiceScopeFactory`), mở connection qua `Database.OpenConnectionAsync`, `SqliteConnection.BeginTransaction(deferred: false)` (`BEGIN IMMEDIATE`), gắn bằng `Database.UseTransactionAsync`, commit trong helper, rollback với `CancellationToken.None` khi lỗi/hủy, luôn dispose transaction/đóng connection và khôi phục `DefaultTimeout`.
- `WriteTransactionOptions`: 3 lượt thử, backoff 50ms/150ms, `DefaultTimeout` 2 giây cho connection của lượt thử. Chỉ retry `SQLITE_BUSY` (mã chính 5, gồm 261 BUSY_RECOVERY và 517 BUSY_SNAPSHOT); `SQLITE_LOCKED` (6), cancellation, lỗi nghiệp vụ và commit không xác định **không** retry.
- `AdminAccountService`: `SetActiveAsync`, `SetRoleAsync`, `SoftDeleteAsync` trả `AdminOperationResult` (miền). Mỗi attempt đọc lại phiên, người gọi, target, Version và số Admin hiệu lực từ DB. Thứ tự: session → quyền Admin → target tồn tại → Version → LastAdmin → SelfAction → ghi (Version+1, UpdatedAt) → thu hồi. No-op (trạng thái đã đúng) không tăng Version, không đổi UpdatedAt, không thu hồi.
- `SessionService.RevokeAllAsync` được tái sử dụng trong cùng transaction; token xác minh (`UsedAt == null && RevokedAt == null`) đặt `RevokedAt` khi khóa/xóa mềm.
- Lưu ý giới hạn bằng chứng: `BEGIN` do provider phát qua native API (không phải `DbCommand`), nên interceptor không thấy lệnh này; thời gian chờ khóa do `SqliteConnection.DefaultTimeout` quyết định và được đo bằng Stopwatch trong test, không suy từ công thức.
- AdminUsersController gọi AdminAccountService và AdminWrites. ResetAdminPasswordAsync chỉ thu hồi phiên đích. Bootstrap chạy qua CLI. EmailVerificationService xử lý xác minh và gửi lại.
- P1.5-R1 (rà lifecycle transaction): retry chỉ khi lượt trước đã rollback/cleanup an toàn. Rollback thất bại → `WriteRollbackException`, commit không xác định → `WriteCommitException`, cleanup (detach/dispose/close) thất bại → `WriteCleanupException`; cả ba **không retry**. Quyết định retry được đưa ra sau `finally`, nên BUSY chỉ retry khi cleanup đã thành công. Kết quả miền lỗi bị rollback thay vì commit. Cleanup lỗi được log, không bị nuốt im lặng và không che exception gốc; không log cookie, token, password, hash hay connection string.
- `SetRoleAsync` chỉ nhận đúng `"User"`/`"Admin"` (phân biệt hoa thường); input khác (kể cả role lạ đã có trong DB, rỗng, khoảng trắng, null) → `InvalidRole`, không đổi DB/Version/UpdatedAt/phiên/token và không tạo role. Whitelist claim từ DB chuyển P1.6.
- `LastAdmin` luôn được kiểm trước `SelfAction`.
- P1.6: `ResolvedRole` là whitelist đúng `User`/`Admin` (phân biệt hoa thường). `Admin` chỉ có claim khi `EmailConfirmed = true`; Admin chưa xác nhận không có claim và không bị đổi thành User. Role khác (Moderator, Premium…), null hoặc rỗng không nhận claim; không cấp quyền từ email, tên hiển thị hay cache. Dùng chung cho sign-in (`AuthController`) và validate request (`SessionValidator.ValidateAsync`).
- Giới hạn bằng chứng: cancellation được kiểm trước thao tác, trong backoff và sau UPDATE thật trước commit; không giả định cancellation ngắt ngay lệnh native SQLite đang chờ lock. Khoảng 5–12s của T-A-7 chỉ là tolerance môi trường test, không chứng minh luôn đáp ứng ngân sách 7 giây.

## Quy tắc Admin cuối cùng (D21)
Điều kiện đếm: chỉ Admin có `IsActive`, `EmailConfirmed`, `DeletedAt IS NULL`, role Admin.

### Cách lấy transaction không deferred với EF Core 10 + Microsoft.Data.Sqlite

- Microsoft.Data.Sqlite hỗ trợ `SqliteConnection.BeginTransaction(deferred: false)` → phát `BEGIN IMMEDIATE` (giữ write lock ngay). Đã có trong API của provider.
- WriteTransaction lấy transaction immediate trên chính connection của DbContext rồi gắn vào EF để các thao tác cùng tham gia.

```text
if (db.Database.CurrentTransaction is not null) → lỗi lập trình, không lồng transaction
var connection = (SqliteConnection)db.Database.GetDbConnection();
await connection.OpenAsync(ct);                       // cùng connection với DbContext
await using var tx = connection.BeginTransaction(deferred: false);   // BEGIN IMMEDIATE
await db.Database.UseTransactionAsync(tx, ct);        // EF dùng đúng transaction này
... đọc/ghi qua db, mọi lệnh nằm trên connection đó ...
await tx.CommitAsync(ct);
```

- Không mở connection thứ hai cho cùng DbContext; không `BeginTransaction` lồng nhau; không trộn `ExecuteSqlRaw("BEGIN")` với transaction của EF.

### Các bước trong giao dịch thay đổi quyền/trạng thái

1. Giữ write lock (`BEGIN IMMEDIATE`) trước khi kiểm tra bất biến.
2. Đọc lại session và tài khoản người gọi từ DB.
3. Kiểm quyền người gọi còn hợp lệ (không bị khóa/xóa/hạ quyền giữa chừng); nếu phiên đã bị thu hồi → **401 `session_invalid`**, còn phiên nhưng thiếu quyền → **403 `forbidden`**.
4. Đọc lại trạng thái và `Version` đối tượng; khác request → **409 `stale_version`**.
5. Kiểm tự khóa/tự xóa/tự hạ quyền → 400/409.
6. Nếu thao tác làm giảm Admin hiệu lực, đếm còn lại; còn 0 → **409 `last_admin`**.
7. Cập nhật trạng thái và tăng `Version`.
8. Thu hồi phiên và token của đối tượng.
9. Commit.
10. Lỗi bất kỳ → rollback toàn bộ.

### Phân biệt lỗi

| Sự kiện | Phản hồi | Xử lý |
|---|---|---|
| `SQLITE_BUSY` (writer khác giữ lock) | Retry có giới hạn khi thao tác idempotent/an toàn; hết lượt → **503** | Backoff ngắn, không retry vô hạn |
| `SQLITE_LOCKED` (lock nội bộ connection, ví dụ đọc chưa đóng) | Không retry mù | Điều tra reader/connection chưa dispose, transaction lồng |
| Version lệch | **409 `stale_version`** | Bắt buộc tải lại |
| Admin cuối | **409 `last_admin`** | Chỉ khi bất biến thật sự bị vi phạm |
| Phiên người gọi bị thu hồi | **401 `session_invalid`** | Đăng nhập lại |
| Người gọi còn phiên, thiếu quyền | **403 `forbidden`** | Không đăng xuất |

Không mặc định mọi request cạnh tranh đều là `last_admin`.

### Bảng interleaving hai Admin khóa nhau

A và B đều là Admin hiệu lực. A gửi khóa B, B gửi khóa A.

| Bước | Giao dịch A | Giao dịch B | DB Users | Ghi chú |
|---|---|---|---|---|
| 1 | `BEGIN IMMEDIATE` (lock) | xin `BEGIN IMMEDIATE` → `SQLITE_BUSY`/chờ | A,B active | B chờ lock |
| 2 | Đọc lại A: Admin hợp lệ | – | – | – |
| 3 | Đọc B, version khớp | – | – | – |
| 4 | Đếm Admin = 2, khóa B còn 1 | – | – | Không phải last_admin |
| 5 | B inactive, version+1, thu hồi phiên B | – | A active, B inactive | – |
| 6 | Commit | – | – | A nhả lock |
| 7 | – | Lấy lock, đọc lại **người gọi B** | – | B đã inactive/phiên thu hồi → **401 `session_invalid`** |
| 8 | – | Rollback | A active, B inactive | Còn ≥1 Admin có thể đăng nhập |

Nếu B lấy lock trước, kết quả đối xứng. Nếu cả hai đều không biết người kia inactive (ví dụ lỗi thiết kế), ca T-A-1 phải bắt. Trạng thái cuối chấp nhận: đúng một trong hai bị khóa, người còn lại đăng nhập được.

Nếu hai Admin cùng sửa **một** tài khoản C: người thứ hai nhận 409 `stale_version` (version đổi sau commit của người thứ nhất).

## Từ chưa có Admin đến bootstrap

1. Hợp đồng nâng cấp gán User và yêu cầu xác minh nếu không có bằng chứng cũ. Đã kiểm chứng với DB nâng cấp từ F0 trên Batch 02.
2. CLI `--task bootstrap-admin` đọc BootstrapAdmin qua IConfiguration, tạo Admin chờ và gửi xác minh. Không có API bootstrap công khai.
3. Chạy lại không ghi đè mật khẩu hoặc nâng quyền email trùng; nếu chưa xác nhận thì có quy trình gửi lại thư.
4. Không gán Admin theo người đăng ký đầu tiên.

Quy trình CLI đã được kiểm trên SQLite tạm và Testing outbox. SMTP thật thuộc TV3. Xem [cấu hình](README.md).

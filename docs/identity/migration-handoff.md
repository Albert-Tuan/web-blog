# Bàn giao migration cho TV3

TV3 sở hữu migration và snapshot. TV1 sở hữu backfill Identity. Đã kiểm trên SQLite tạm, chưa chạy trên dữ liệu thật. Các bước dưới đây là hợp đồng nghiệm thu.

**Batch 02.** Trên DB nâng từ F0, migration P5 giữ EmailConfirmed=false (QA-01). Login đúng mật khẩu trả 403 email_unconfirmed. Sau resend và xác minh, mật khẩu gốc dùng được. Không suy ra trạng thái các DB đã áp dụng phiên bản migration cũ. TV3 cần đối soát riêng vì EF không chạy lại migration đã có trong history.

**QA-02 còn mở.** SQL ghép tên và email vào SearchText trước backfill. TL yêu cầu chuỗi rỗng tại bước này. CLI chuẩn hóa khóa tìm kiếm và lần chạy thứ hai giữ nguyên dữ liệu. TV2/TV3 cần quyết định cách xử lý email lịch sử trong Post.Author (QA-04).

## Phân chia trách nhiệm (D20)

### A. Official migration · TV3 sở hữu

- Seed `Roles` với ID/Code ổn định: `1 User`, `2 Admin` (trước mọi FK `RoleId`).
- Gán `RoleId = 1` mặc định cho tài khoản cũ.
- Khởi tạo trường bắt buộc cho dòng cũ: `IsActive = 1`, `EmailConfirmed = 0`, `DeletedAt = NULL`, `UpdatedAt = CreatedAt`, `Version = 1`, `SearchText = ''` (giá trị tạm **không** dùng làm sentinel quyền; TV1 backfill tính lại thành `SearchKey.From(DisplayName + ' ' + Email)`), `DisplayName = 'Thành viên ' || Id`.
- Đổi `PasswordHash` thành nullable và bỏ `.IsRequired()`.
- Tạo bảng `ExternalLogins`, `EmailVerifications`; FK, index, unique.
- Xử lý thứ tự dữ liệu trước FK và cột NOT NULL (SQLite có thể phải rebuild bảng).
- Lập kế hoạch **thu hồi phiên cũ một lần** tại thời điểm chuyển đổi chính thức (xem C).
- **Không** xóa bài viết, không đổi `Posts.AuthorId`.

### B. Identity backfill · TV1 sở hữu (`--task backfill`)

Đã triển khai ở P1.2 (`Modules/Identity/IdentityBackfill.cs`, gọi qua `IdentityModule.BackfillAsync`):

- Đọc theo lô 200 dòng, sắp theo `Id` tăng bằng keyset (ID không liên tục vẫn xử lý đúng), chỉ tải `Id, DisplayName, Email, SearchText`.
- Tính `SearchText = SearchKey.From(DisplayName + ' ' + Email)` bằng `AccountNormalization` (dùng chung với đăng ký).
- So sánh ordinal; chỉ ghi cột `SearchText` của dòng khác bằng `ExecuteUpdateAsync`, mỗi lô một transaction.
- Chạy nhiều lần không đổi gì thêm (lần hai ghi 0 dòng).
- **Không** chuẩn hóa lại cột nguồn, không tăng `Version`, không đổi `UpdatedAt`, không reset `RoleId`, `IsActive`, `EmailConfirmed`, `DeletedAt`, mật khẩu hay hồ sơ hợp lệ.
- **Không** thu hồi phiên; không tạo Admin. Thu hồi phiên cũ và chuyển đổi một lần vẫn thuộc migration TV3 theo D20/D24.
- Lỗi ở giữa lô rollback cả lô; các lô trước đã commit giữ nguyên và lần chạy sau hội tụ.

### C. MigrationState

Chưa thêm bảng `MigrationState`. Tận dụng `__EFMigrationsHistory`: mỗi migration chỉ chạy một lần trên một DB, nên thao tác chuyển đổi một lần (thu hồi phiên cũ, đặt giá trị ban đầu) đặt trong migration của TV3 là đủ và tự nhiên idempotent theo lịch sử migration. Điều này áp dụng cho cả migration P1 và migration dữ liệu chuyển P2 (D24).

Nếu về sau chứng minh không đủ, cần phản ví dụ cụ thể (ví dụ cần đánh dấu tiến trình backfill dài bị ngắt giữa chừng), khi đó đề xuất thay thế và xin TL duyệt. Không tự bổ sung schema.

## Trình tự nâng cấp (D24)

Bắt buộc theo đúng thứ tự dưới. Không copy riêng file `.db` khi còn tiến trình ghi, không bỏ qua WAL.

1. **Dừng API và mọi tiến trình ghi.**
2. **Backup SQLite nhất quán**: `sqlite3 webblog.db ".backup 'pre-p1.db'"` (gồm cả nội dung WAL đang cần), ghi SHA code và `__EFMigrationsHistory`.
3. **Xác minh khả năng đọc/khôi phục bản backup**: mở file backup chỉ đọc, chạy `PRAGMA integrity_check`, đếm vài bảng chính.
4. **Migration** (seed role, cột mới, FK, bảng mới, PasswordHash nullable).
5. **Identity backfill**: `--task backfill` (TV1).
6. Cùng lệnh backfill gọi tiếp BlogModule và ServicesModule. Mỗi module chịu trách nhiệm về dữ liệu của mình.
7. **Kiểm tra FK, dữ liệu và session** bằng truy vấn chỉ đọc bên dưới.
8. **Khởi động ứng dụng.**
9. **Nếu lỗi**: dừng, khôi phục bản backup **và** code tương thích với bản backup đó, sửa rồi lặp lại từ bước 1.

Phân biệt hai thời điểm: **P1** (register vẫn 201 + phiên, chưa bật xác nhận email) và **P2** (register 202, bật mail/xác nhận).

Ở P1 **không bật** yêu cầu xác nhận email vì chưa có luồng gửi lại email hoạt động; user cũ có `EmailConfirmed=0` nhưng P1 vẫn cho đăng nhập theo hành vi hiện tại (chưa chặn). Việc chặn `email_unconfirmed` chỉ bật ở P2.

### Tài khoản và phiên phát sinh giữa P1 và P2

Migration P1 chỉ xử lý dòng tồn tại tại thời điểm chạy. Tài khoản tạo sau migration (vẫn 201 + phiên ở P1) **không** bị nó xử lý. Hai tình huống:

**Tình huống 1 — P1 đã triển khai riêng và có tài khoản phát sinh trước khi bật P2.**
TV3 dùng **một migration dữ liệu riêng, chạy một lần** cho bước chuyển P2 khi cần. Bước này xử lý các tài khoản thuộc phạm vi chuyển đổi, còn chưa xác nhận (`EmailConfirmed=0`) và chưa xóa (`DeletedAt IS NULL`), đồng thời thu hồi phiên tương ứng. Không reset quyền hay trạng thái tài khoản. Không tạo bảng `MigrationState`, không thêm CLI có nhãn riêng: dấu hiệu dựa trên trạng thái thật và tính một lần nhờ `__EFMigrationsHistory`.

**Tình huống 2 — P1 và P2 chưa từng triển khai riêng trên DB dùng chung.**
TV3 hợp nhất bước chuyển đổi vào migration tích hợp đầu tiên; không cần migration dữ liệu bổ sung.

## Làm mới DB test

DB test dùng `EnsureCreated` trên file tạm mỗi suite (`IdentityHost`), không trộn `Migrate`. Sau khi schema đổi, chạy lại suite là có schema mới. Cần kiểm migration thật thì tạo file tạm riêng và chạy `--task migrate` (như `tests/identity/ui/host.js`).

## Backfill chạy lại an toàn

| Bước | Điều kiện | Hành động | Chứng minh lần 2 không đổi |
|---|---|---|---|
| Tính SearchText | giá trị khác `SearchKey.From(...)` | Ghi giá trị mới | Lần 2 mọi dòng khớp → không ghi |
| Giữ quyền | – | Không chạm Role/Active/Confirmed/Deleted/Password/Version/UpdatedAt | Ảnh chụp toàn bộ cột trước/sau giống nhau (P12-06) |
| Phiên | – | Không xóa phiên | Số phiên không đổi |

Vì backfill không còn thu hồi phiên, nó không thể ảnh hưởng quyền hay trạng thái; thu hồi phiên chỉ xảy ra một lần trong migration chuyển đổi.

## Bảng trước/sau (mẫu, điền khi chạy)

| Loại | Trước | Sau | Ghi chú |
|---|---|---|---|
| Tổng Users | | | |
| Role User / Admin | | | Migration + backfill không tạo Admin |
| EmailConfirmed true/false | | | User cũ thành false |
| IsActive true/false | | | User cũ true |
| PasswordHash null/không | | | Chỉ Google-only null |
| AuthSessions | | | Thu hồi một lần ở thời điểm chuyển đổi |
| Posts.AuthorId null/không | | | Không đổi |
| FK/unique/index | | | `NormalizedEmail`, `(Provider,Subject)`… |
| Tên công khai | | | `Thành viên {id}` |
| Lịch sử bài | | | Không mất |
| SearchText | | | Không rỗng sau Identity backfill |

## Truy vấn kiểm chứng chỉ đọc (ví dụ, chưa chạy)

```sql
SELECT count(*) FROM Users WHERE RoleId IS NULL OR DisplayName IS NULL OR SearchText IS NULL;
SELECT Id, Code, IsSystem FROM Roles ORDER BY Id;            -- mong đợi (1,User,1),(2,Admin,1)
SELECT count(*) FROM Users WHERE PasswordHash IS NULL;        -- 0 ở P1 (chưa có Google-only)
SELECT count(*) FROM AuthSessions s JOIN Users u ON u.Id = s.UserId WHERE u.DeletedAt IS NOT NULL;
SELECT NormalizedEmail, count(*) FROM Users GROUP BY NormalizedEmail HAVING count(*) > 1;
SELECT count(*) FROM Posts WHERE AuthorId IS NOT NULL;
SELECT count(*) FROM Users WHERE SearchText = '';             -- 0 sau backfill
```

### Kiểm dữ liệu cũ trước khi áp 21 CHECK (P1.6)

TV3 chạy các truy vấn **chỉ đọc** sau trên bản backup trước khi tạo migration có CHECK; mọi dòng trả về là dữ liệu phải sửa tay hoặc quyết định trước khi áp constraint:

```sql
-- Roles
SELECT Id FROM Roles WHERE length(Code) NOT BETWEEN 1 AND 20;
SELECT Id FROM Roles WHERE length(Description) > 200;
SELECT Id FROM Roles WHERE IsSystem NOT IN (0,1);
-- Users
SELECT Id FROM Users WHERE length(Email) NOT BETWEEN 1 AND 254;
SELECT Id FROM Users WHERE length(NormalizedEmail) NOT BETWEEN 1 AND 254;
SELECT Id FROM Users WHERE length(DisplayName) NOT BETWEEN 2 AND 80;
SELECT Id FROM Users WHERE BirthYear IS NOT NULL AND BirthYear < 1900;
SELECT Id FROM Users WHERE Address IS NOT NULL AND length(Address) > 255;
SELECT Id FROM Users WHERE PhoneNumber IS NOT NULL AND length(PhoneNumber) > 20;
SELECT Id FROM Users WHERE IsActive NOT IN (0,1) OR EmailConfirmed NOT IN (0,1);
SELECT Id FROM Users WHERE typeof(Version) <> 'integer' OR Version < 1;
SELECT Id FROM Users WHERE UpdatedAt < CreatedAt;
-- AuthSessions
SELECT Id FROM AuthSessions WHERE length(Id) NOT BETWEEN 1 AND 32;
-- ExternalLogins
SELECT Id FROM ExternalLogins WHERE length(Provider) NOT BETWEEN 1 AND 50;
SELECT Id FROM ExternalLogins WHERE length(Subject) NOT BETWEEN 1 AND 255;
-- EmailVerifications
SELECT Id FROM EmailVerifications WHERE length(TokenHash) NOT BETWEEN 1 AND 64;
SELECT Id FROM EmailVerifications WHERE ExpiresAt <= CreatedAt;
SELECT Id FROM EmailVerifications WHERE UsedAt IS NOT NULL AND (UsedAt < CreatedAt OR UsedAt >= ExpiresAt);
SELECT Id FROM EmailVerifications WHERE RevokedAt IS NOT NULL AND RevokedAt < CreatedAt;
SELECT Id FROM EmailVerifications WHERE UsedAt IS NOT NULL AND RevokedAt IS NOT NULL;
```

Lưu ý: `DisplayName` mặc định cho tài khoản cũ phải đúng `'Thành viên ' || Id` (≥ 2 ký tự) trước CK-U03; `UpdatedAt` phải `>= CreatedAt` trước CK-U10.

### CHECK trong migration (TV3)

Migration P5 đã có 21 CHECK. REL-03 xác nhận từng điều kiện trên DB fresh và F0 upgrade bằng ghi hợp lệ và ghi vi phạm, kiểm đúng tên và mã SQLite. P16 kiểm model qua EnsureCreated, riêng P16-14 so với mã migration F0 lịch sử. Xem [ma trận 04B](../qa/tv1-reliability-04b.md). QA-02 vẫn làm smoke báo lỗi trước backfill.

## Ranh giới P1 register 201 / P2 register 202

F0/P1 là mốc lịch sử. P2–P5 dùng 202, không cấp phiên sau đăng ký. Smoke đã dùng quy trình xác minh. TV3 phụ trách mail và cấu hình triển khai.

# Schema Identity

Mức chứng cứ: các bảng hiện có đối chiếu `Models/*.cs`, `Data/BlogDbContext.cs` và `Migrations/BlogDbContextModelSnapshot.cs` tại `186a9f9`. Bảng mới đã có trong EF model và đã kiểm chứng bằng EnsureCreated; **migration chính thức chưa có** (pending TV3), luồng nghiệp vụ P2/P5 chưa triển khai.

> P1.1 (D28): entity mới nằm trong `Modules/Identity/Models` và `Modules/Identity/Data` (không ở `Models/` chung) để `check_scope.py` nhận đúng TV1. `AppUser` và `AuthSession` giữ nguyên vị trí cũ.

## ERD

```mermaid
erDiagram
    Roles ||--o{ Users : "RoleId (Restrict)"
    Users ||--o{ AuthSessions : "UserId (Cascade)"
    Users ||--o{ ExternalLogins : "UserId (Cascade)"
    Users ||--o{ EmailVerifications : "UserId (Cascade)"
    Users o|--o{ Posts : "AuthorId (SetNull, nullable)"
    Roles {
        int Id PK
        string Code UK
        string Description
        bool IsSystem
    }
    Users {
        int Id PK
        string Email
        string NormalizedEmail UK
        string PasswordHash "nullable"
        int RoleId FK
        bool IsActive
        bool EmailConfirmed
        datetime DeletedAt "nullable"
        int Version
    }
    AuthSessions {
        string Id PK
        int UserId FK
        datetime ExpiresAt
    }
    ExternalLogins {
        int Id PK
        int UserId FK
        string Provider
        string Subject
    }
    EmailVerifications {
        int Id PK
        int UserId FK
        string TokenHash UK
        datetime ExpiresAt
    }
    Posts {
        int Id PK
        int AuthorId FK "nullable"
        string Author
    }
```

Cardinality: một User có 0..n phiên, 0..n external login, 0..n token xác minh, 0..n bài; mỗi User đúng một Role; mỗi AuthSession/ExternalLogin/EmailVerification thuộc đúng một User. Bảng Services (premium, payment…) chưa có: chỉ ràng buộc dự kiến là tham chiếu `Users.Id` với `Restrict`/`SetNull`, không phụ thuộc cột mới của TV1.

## Bảng cột

Ghi chú chung: EF Core 10 + SQLite lưu `int`→`INTEGER`, `string`→`TEXT`, `bool`→`INTEGER` 0/1, `DateTime`→`TEXT` ISO 8601. Mọi `DateTime` là UTC; cột chuyển đổi bằng `HasConversion` để trả lại `DateTimeKind.Utc`. Kiểu C# dùng `DateTime` cho cột cũ (giữ) và `DateTime?` cho cột mới. Cột thời gian **nullable** ở P1 chỉ có `Users.DeletedAt`, `EmailVerifications.UsedAt`, `EmailVerifications.RevokedAt`; `CreatedAt`, `UpdatedAt`, `ExpiresAt` là bắt buộc.

## Mặc định truy vấn danh sách (Spec 1.1)

- users/admins: `sortBy=createdAt` mặc định, `sortOrder=desc`, khóa phụ `Id` cùng chiều.
- roles: `sortBy=code` mặc định, `sortOrder=asc`.

## SearchText

`SearchText = SearchKey.From(DisplayName + " " + Email)` (tên và email). D18 yêu cầu tìm theo số điện thoại nhưng P1.1 **chưa** đưa số điện thoại vào `SearchText`; tra cứu số điện thoại dùng riêng `PhoneNumber` đã chuẩn hóa khi làm P4. Không thêm cột hay endpoint tìm kiếm ở P1; P1.2 lo backfill hàng loạt.

### Users (AppUser)

| Cột | Kiểu C# | SQLite | Null | Dài | Ràng buộc / default | Kiểm ở API |
|---|---|---|---|---|---|---|
| Id | int | INTEGER | Không | – | PK autoincrement | – |
| Email | string | TEXT | Không | 254 | required, unique qua NormalizedEmail | trim (giá trị hiển thị), ≤254, `EmailAddress` |
| NormalizedEmail | string | TEXT | Không | 254 | **unique index** (ĐÃ CÓ) | `Email.Trim().ToUpperInvariant()` — **không** dùng SearchKey |
| PasswordHash | string? | TEXT | **Có** (từ P1) | – | Google-only để null | login hash rỗng phải fail |
| DisplayName | string | TEXT | Không | 80 | required, 2–80 sau trim | NFC rồi trim, validation tên |
| BirthYear | int? | INTEGER | Có | – | – | trống hoặc 1900..năm hiện tại |
| Address | string? | TEXT | Có | 255 | – | trim, ≤255 |
| PhoneNumber | string? | TEXT | Có | 20 | – | 8–15 chữ số, cho `+` đầu |
| RoleId | int | INTEGER | Không | – | FK Roles, **Restrict**, default 1 | không nhận từ đăng ký |
| IsActive | bool | INTEGER | Không | – | default true | Admin không tự khóa |
| EmailConfirmed | bool | INTEGER | Không | – | default false | – |
| DeletedAt | DateTime? | TEXT | Có | – | – | xóa mềm |
| UpdatedAt | DateTime | TEXT | Không | – | UTC | đặt mỗi lần ghi |
| Version | int | INTEGER | Không | – | default 1, **concurrency token** | so version trong request |
| SearchText | string | TEXT | Không | – | từ `SearchKey.From(DisplayName + " " + Email)` | tính server-side |
| CreatedAt | DateTime | TEXT | Không | – | UTC (ĐÃ CÓ) | – |

### Roles

| Cột | Kiểu | SQLite | Null | Ràng buộc |
|---|---|---|---|---|
| Id | int | INTEGER | Không | PK; seed 1 = User, 2 = Admin |
| Code | string(20) | TEXT | Không | unique, bất biến |
| Description | string(200) | TEXT | Không | – |
| IsSystem | bool | INTEGER | Không | true |

### AuthSessions (ĐÃ CÓ)

| Cột | Kiểu | SQLite | Null | Ràng buộc |
|---|---|---|---|---|
| Id | string(32) | TEXT | Không | PK |
| UserId | int | INTEGER | Không | FK Users **Cascade**; index `UserId` đã có |
| ExpiresAt | DateTime | TEXT | Không | index `ExpiresAt` đã có |

Không thêm cột; phiên hết hạn hoặc bị thu hồi thì xóa dòng (hiện `StartSession`/`Logout` dùng `ExecuteDelete`).

### ExternalLogins (ĐÃ CÓ TRONG EF MODEL)

| Cột | Kiểu | Null | Ràng buộc |
|---|---|---|---|
| Id | int | Không | PK |
| UserId | int | Không | FK Users Cascade |
| Provider | string(50) | Không | – |
| Subject | string(255) | Không | – |
| CreatedAt | DateTime | Không | UTC |

Unique: `(Provider, Subject)` và `(UserId, Provider)`. Không lưu access token.

### EmailVerifications (ĐÃ CÓ TRONG EF MODEL)

| Cột | Kiểu | Null | Ràng buộc |
|---|---|---|---|
| Id | int | Không | PK |
| UserId | int | Không | FK Users Cascade |
| TokenHash | string(64) | Không | unique |
| ExpiresAt | DateTime | Không | index |
| UsedAt | DateTime? | Có | – |
| RevokedAt | DateTime? | Có | – |
| CreatedAt | DateTime | Không | UTC |

Index `UserId` và `ExpiresAt`.

### Posts.AuthorId (ĐÃ CÓ)

`int?` nullable, FK Users **SetNull**. Xóa mềm user không đụng bài; xóa vật lý (không dùng) sẽ set null. `Post.Author` là `string(254) required`; hiện lưu email cho bài tạo từ API (TV2 sửa).

## Ràng buộc: application hay DB

| Quy tắc | Ở API | Trong DB SQLite |
|---|---|---|
| Email duy nhất | kiểm trước khi insert | **unique index** NormalizedEmail (có) |
| Email hợp lệ, ≤254 | validation DTO | chỉ maxlength qua EF, SQLite không ép length |
| Mật khẩu 12–128 | `IValidatableObject` | – |
| Year/Phone/Address | validation DTO | – |
| Role hợp lệ | service | FK Restrict |
| Version | so trong handler | concurrency token EF (WHERE Version = @p) |
| Admin cuối cùng | transaction + đếm lại | không có constraint; SQLite serialize ghi |
| Độ dài chuỗi, boolean, Version ≥ 1, UpdatedAt ≥ CreatedAt | validation DTO + service | **CHECK** (21 constraint Identity, xem mục CHECK constraints) |

## CHECK constraints (P1.6)

Mức bằng chứng: `docs/identity/schema.md` ghi **EF model verified** và **EnsureCreated verified** (SQLite thật, file tạm); **official migration pending TV3**. DDL tham chiếu là Spec v1.2 `Schema-v1.2.sql` (SHA-256 `e69ad617…f94abe`), không dùng làm EF mapping.

21 CHECK được khai báo bằng EF Fluent API (`ToTable(name, table => table.HasCheckConstraint(...))`) và có tên ổn định:

| ID | Bảng | Tên constraint | Điều kiện |
|---|---|---|---|
| CK-R01 | Roles | `CK_Roles_Code_Length` | `length("Code") BETWEEN 1 AND 20` |
| CK-R02 | Roles | `CK_Roles_Description_Length` | `length("Description") <= 200` |
| CK-R03 | Roles | `CK_Roles_IsSystem_Bool` | `"IsSystem" IN (0, 1)` |
| CK-U01 | Users | `CK_Users_Email_Length` | `length("Email") BETWEEN 1 AND 254` |
| CK-U02 | Users | `CK_Users_NormalizedEmail_Length` | `length("NormalizedEmail") BETWEEN 1 AND 254` |
| CK-U03 | Users | `CK_Users_DisplayName_Length` | `length("DisplayName") BETWEEN 2 AND 80` |
| CK-U04 | Users | `CK_Users_BirthYear_Range` | `"BirthYear" IS NULL OR "BirthYear" >= 1900` |
| CK-U05 | Users | `CK_Users_Address_Length` | `"Address" IS NULL OR length("Address") <= 255` |
| CK-U06 | Users | `CK_Users_PhoneNumber_Length` | `"PhoneNumber" IS NULL OR length("PhoneNumber") <= 20` |
| CK-U07 | Users | `CK_Users_IsActive_Bool` | `"IsActive" IN (0, 1)` |
| CK-U08 | Users | `CK_Users_EmailConfirmed_Bool` | `"EmailConfirmed" IN (0, 1)` |
| CK-U09 | Users | `CK_Users_Version_Positive` | `typeof("Version") = 'integer' AND "Version" >= 1` |
| CK-U10 | Users | `CK_Users_UpdatedAt_After_CreatedAt` | `"UpdatedAt" >= "CreatedAt"` |
| CK-S01 | AuthSessions | `CK_AuthSessions_Id_Length` | `length("Id") BETWEEN 1 AND 32` |
| CK-E01 | ExternalLogins | `CK_ExternalLogins_Provider_Length` | `length("Provider") BETWEEN 1 AND 50` |
| CK-E02 | ExternalLogins | `CK_ExternalLogins_Subject_Length` | `length("Subject") BETWEEN 1 AND 255` |
| CK-V01 | EmailVerifications | `CK_EmailVerifications_TokenHash_Length` | `length("TokenHash") BETWEEN 1 AND 64` |
| CK-V02 | EmailVerifications | `CK_EmailVerifications_ExpiresAt_After_CreatedAt` | `"ExpiresAt" > "CreatedAt"` |
| CK-V03 | EmailVerifications | `CK_EmailVerifications_UsedAt_Range` | `"UsedAt" IS NULL OR ("UsedAt" >= "CreatedAt" AND "UsedAt" < "ExpiresAt")` |
| CK-V04 | EmailVerifications | `CK_EmailVerifications_RevokedAt_Range` | `"RevokedAt" IS NULL OR "RevokedAt" >= "CreatedAt"` |
| CK-V05 | EmailVerifications | `CK_EmailVerifications_UsedAt_RevokedAt_MutuallyExclusive` | `"UsedAt" IS NULL OR "RevokedAt" IS NULL` |

Ghi chú:
- CK-U04..U06 và Spec dùng dạng `X IS NULL OR ...` tường minh (SQLite coi NULL của `X >= 1900` là "đạt", nhưng viết tường minh để DDL đọc đúng ý).
- Trạng thái từng bảng: `Roles`, `Users`, `AuthSessions` đã có migration cũ một phần; `ExternalLogins`, `EmailVerifications` mới chỉ có trong EF model + EnsureCreated, chưa có migration chính thức và chưa có luồng nghiệp vụ (P2/P5). Schema sẵn sàng không đồng nghĩa chức năng hoàn thành.
- Không thêm `RoleId IN (1,2)`, `Role.Code IN ('User','Admin')`, CHECK phụ thuộc năm hiện tại hay CHECK ngoài 21 điều kiện đã duyệt.
- `HasMaxLength` là metadata EF (SQLite không ép độ dài); CHECK mới là ràng buộc vật lý.
- SQLite không có CHECK phức tạp được EF sinh tự động ở các module khác; với Identity, 21 CHECK trên là ràng buộc vật lý thực tế (P16 kiểm bằng ghi dữ liệu thật).

## PasswordHash nullable

Hiện `AppUser.PasswordHash` là `string` non-null và `BlogDbContext` gọi `.IsRequired()`; snapshot cũng `IsRequired`. Khi có Google-only phải sửa **cả hai**: đổi kiểu model thành `string?`, bỏ `.IsRequired()` (hoặc `.IsRequired(false)`), và TV3 sinh migration đổi cột. Đăng nhập phải coi hash rỗng/null là không thể xác thực mật khẩu. Code P1.1 (`AuthController.Login`) kiểm `!string.IsNullOrEmpty(user?.PasswordHash)` **trước** khi xét kết quả xác minh: tài khoản không có hash thật vẫn chạy phép tính trên dummy hash để giữ luồng xử lý tương tự, nhưng luôn trả 401 chung, không tạo phiên, không rehash. Không phụ thuộc vào việc `VerifyHashedPassword` với null trả `Failed`.

Lưu ý: dummy hash giữ cho luồng xử lý tương tự, **không** bảo đảm thời gian đáp ứng bằng nhau hoàn toàn (khác biệt do nhánh kiểm tra hash null, DB lookup và mạng vẫn còn).


## Version

`Version` là `int` do **ứng dụng tăng**, không phải `rowversion` của SQL Server. SQLite không tự sinh giá trị. Thiết kế: request gửi `version`; handler tải entity, so với `version`, nếu khác trả **409 `stale_version`**; nếu bằng thì sửa, `Version++`, `UpdatedAt = now`, lưu. EF concurrency token đặt `IsConcurrencyToken()` để `UPDATE ... WHERE Id=@id AND Version=@old`, nếu 0 dòng thì bắt `DbUpdateConcurrencyException` → 409. Hai bước (so trước, token khi ghi) cùng bảo vệ; token là chốt cuối khi có race.

## Chuẩn hóa chuỗi (D17)

Hai mục đích khác nhau, không dùng lẫn:

| Giá trị | Công thức | Dùng cho |
|---|---|---|
| `Email` | `Trim()` giữ giá trị hiển thị | Response, hiển thị |
| `NormalizedEmail` | `Trim().ToUpperInvariant()` | **unique identity key**, tra cứu đăng nhập |
| `DisplayName` | `Normalize(NFC).Trim()` | Hiển thị, tên tác giả |
| `SearchText` | `SearchKey.From(DisplayName + " " + Email)` = `NFC → Trim → ToUpperInvariant → NFC` | Tìm kiếm danh sách |

Không đổi unique key của tài khoản cũ trong P1. Nếu sau này đổi normalization email (ví dụ dùng SearchKey) phải kiểm tra collision trước và có migration riêng; email Unicode khác nhau có thể gộp sau NFC nên không tự đổi.

### Giới hạn Unicode của NormalizedEmail (D26)

`NormalizedEmail = Trim().ToUpperInvariant()` **không** chuẩn hóa Unicode. Hệ quả đã biết:

- Cùng một email gõ dạng NFC và NFD (ví dụ `ế` dựng sẵn so với `e` + dấu tổ hợp) tạo ra hai `NormalizedEmail` khác nhau → có thể tồn tại hai tài khoản trông giống hệt nhau.
- `ToUpperInvariant` không gộp các biến thể khác như ký tự tương đương case-fold đầy đủ, zero-width, hay homoglyph.
- Tra cứu đăng nhập chỉ khớp khi chuỗi gửi lên cho cùng `NormalizedEmail` sau trim/upper.

Đây là giới hạn được chấp nhận ở P1; không đổi thuật toán hay unique key. Nếu cần đóng, phải chuẩn hóa NFC trước khi so và có migration kiểm collision.

## Giữ dữ liệu cũ

- Giữ `Id`, `Email`, `NormalizedEmail` unique, `Post.AuthorId` và lịch sử bài.
- Xóa mềm chỉ đặt `DeletedAt`, `IsActive=false`, thu hồi phiên/token; **không** `DELETE`.
- `Post.AuthorId` SetNull chỉ xảy ra nếu xóa vật lý; quy trình không làm vậy.
- Tên công khai cho user cũ: `DisplayName = "Thành viên {id}"` theo đặc tả. Không đưa email vào tên tác giả; xử lý `Post.Author` cũ giao TV2.

## Kế hoạch tạo schema / nâng cấp / xác minh / hoàn tác

Phân biệt việc TV3 làm trong **migration** và TV1 làm bằng **CLI sau migration**.

1. **Tạo schema mới** (DB rỗng): migration tạo Roles với seed trước, thêm cột Users có default hợp lệ, FK RoleId, bảng mới. TV3 sở hữu migration/snapshot.
2. **Nâng cấp dữ liệu** (DB có user cũ):
   - Migration seed Roles (1,2) **trước** khi thêm FK.
   - Thêm cột nullable hoặc có default; gán cho user cũ: `RoleId=1`, `IsActive=1`, `EmailConfirmed=0`, `DisplayName='Thành viên ' || Id`, `Version=1`, `UpdatedAt=CreatedAt`.
   - Chỉ sau khi mọi dòng hợp lệ mới siết NOT NULL/FK (SQLite cần rebuild bảng hoặc `PRAGMA foreign_keys` đúng thứ tự do EF sinh).
   - Không đặt NOT NULL cho `PasswordHash` nữa.
3. **Sau migration, TV1 chạy CLI** `--task backfill` chỉ để tính `SearchText` (dữ liệu dẫn xuất), trong transaction riêng, chạy lại an toàn. Không thu hồi phiên trong backfill; việc thu hồi phiên cũ một lần nằm ở migration chuyển đổi (xem [migration-handoff.md](migration-handoff.md)). Migration **không** phụ thuộc CLI.
4. **Xác minh**: truy vấn chỉ đọc trong [migration-handoff.md](migration-handoff.md).
5. **Hoàn tác**: backup file SQLite trước khi nâng; khôi phục bằng cách thay file/`sqlite3 .restore`, không viết down migration phức tạp cho dữ liệu.

Vì SQLite không có `ALTER COLUMN` đầy đủ, EF có thể rebuild bảng; cần bật `PRAGMA foreign_keys=OFF` trong lúc rebuild (EF xử lý) và giữ `Posts.AuthorId` không bị set null do rebuild.

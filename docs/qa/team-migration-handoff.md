# Bàn giao migration tổng hợp S5 (`DevDiaryV12`) cho TV3

Tài liệu này là **handoff**, không phải migration chính thức. TV3 là owner của `backend/WebBlog.Api/Migrations/` và tự sinh/kiểm chứng migration `DevDiaryV12` (S5) trên code đã ghép đủ TV1 + TV2 + TV3.

**Cập nhật Batch 02 (FINAL MODEL FREEZE)** — sau khi tích hợp TV2 `7eaa70d` vào `integration/devdiary-v1`: EF model đã **đóng băng**, **giống hệt 100%** EF model tại baseline `a525e64` (so sánh `dotnet ef dbcontext script`: cùng 14 bảng, 13 FK, 13 unique index, 30 index, 57 CHECK, 57 lệnh seed; SQL sinh ra giống từng ký tự). Không còn thay đổi schema nào cần thống nhất giữa ba team; QA-04 đã được TV2 xử lý xong ở tầng ứng dụng, **không đổi schema**.

## 1. Trạng thái hiện tại

- EF model sau integration: **14 bảng**, **13 FK**, **13 unique index**, **30 index**, **57 CHECK constraints**, seed `Roles=2`, `Categories=1`, `Posts=8`, `Tags=21`, `PostTags=24`, `PremiumPlans=1`.
- Lịch sử migration chính thức vẫn dừng ở 3 file: `20261027075101_InitialCreate`, `20261103063046_AddUsersSessionsAndPostOwnership`, `20261228123905_P5GooglePasswordlessAndExternalLogins`. Snapshot cuối cùng có **21 CHECK** (chỉ phạm vi Identity + legacy Posts).
- `dotnet ef migrations has-pending-model-changes` → **Changes have been made to the model since the last migration**.
- `--task migrate` trên DB mới **FAIL** do `PendingModelChangesWarning` (EF Core 10) trước khi tạo schema. **Không suppress warning này.**
- `EnsureCreated` (chỉ Testing) tạo đúng 14 bảng, 57 CHECK, `foreign_key_check` sạch, `integrity_check = ok`; **không** được coi là migration PASS và **không** dùng cho production/upgrade DB legacy.

### Bảng và cột của EF model đóng băng

| Bảng | Số cột | Cột |
|---|---:|---|
| `Users` | 16 | `Id, Email, NormalizedEmail, PasswordHash, DisplayName, BirthYear, Address, PhoneNumber, RoleId, IsActive, EmailConfirmed, DeletedAt, UpdatedAt, Version, SearchText, CreatedAt` |
| `AuthSessions` | 3 | `Id, UserId, ExpiresAt` |
| `EmailVerifications` | 7 | `Id, UserId, TokenHash, ExpiresAt, UsedAt, RevokedAt, CreatedAt` |
| `ExternalLogins` | 5 | `Id, UserId, Provider, Subject, CreatedAt` |
| `Roles` | 4 | `Id, Code, Description, IsSystem` |
| `Posts` | 17 | `Id, AuthorId, Title, Excerpt, Content, Author, PublishedAt, CategoryId, Status, IsPremium, ThumbnailUrl, SearchTitle, SearchExcerpt, SearchContent, UpdatedAt, DeletedAt, Version` |
| `Categories` | 6 | `Id, Name, NormalizedName, Description, CreatedAt, Version` |
| `Tags` | 3 | `Id, Name, NormalizedName` |
| `PostTags` | 3 | `PostId, TagId, Position` |
| `Comments` | 10 | `Id, PostId, UserId, AuthorName, Body, SearchBody, CreatedAt, UpdatedAt, DeletedAt, Version` |
| `Contacts` | 10 | `Id, Name, Email, Subject, Message, SearchText, Status, CreatedAt, UpdatedAt, Version` |
| `PremiumPlans` | 6 | `Id, Code, Name, PriceVnd, DurationDays, IsActive` |
| `Payments` | 14 | `Id, OrderRef, UserId, PlanId, ClientRequestId, AmountVnd, DurationDays, Provider, ProviderTxnId, Status, CreatedAt, PaidAt, UpdatedAt, Version` |
| `Subscriptions` | 4 | `Id, PaymentId, StartsAt, EndsAt` |

Phân bổ 57 CHECK: `Users` 11 · `Posts` 8 · `Payments` 7 · `Contacts` 7 · `EmailVerifications` 5 · `Categories` 4 · `Roles` 3 · `Comments` 3 · `PremiumPlans` 3 · `AuthSessions` 1 · `ExternalLogins` 2 · `Tags` 2 · `PostTags` 1 · `Subscriptions` 1.

13 FK: `Users.RoleId → Roles` (RESTRICT), `AuthSessions/EmailVerifications/ExternalLogins.UserId → Users` (CASCADE), `Posts.CategoryId → Categories` (RESTRICT), `Posts.AuthorId → Users` (SET NULL), `Comments.PostId → Posts` (RESTRICT), `Comments.UserId → Users` (RESTRICT), `PostTags.PostId → Posts` (CASCADE), `PostTags.TagId → Tags` (RESTRICT), `Payments.UserId → Users` (RESTRICT), `Payments.PlanId → PremiumPlans` (RESTRICT), `Subscriptions.PaymentId → Payments` (RESTRICT).

13 unique index: `IX_Users_NormalizedEmail`, `IX_Roles_Code`, `IX_EmailVerifications_TokenHash`, `IX_ExternalLogins_Provider_Subject`, `IX_ExternalLogins_UserId_Provider`, `IX_Categories_NormalizedName`, `IX_Tags_NormalizedName`, `IX_PostTags_PostId_Position`, `IX_PremiumPlans_Code`, `IX_Payments_OrderRef`, `IX_Payments_UserId_ClientRequestId`, `UX_Payments_Success` (partial `Status='Paid' AND ProviderTxnId IS NOT NULL`), `IX_Subscriptions_PaymentId`.

## 2. Phạm vi model cần S5 (so với snapshot P5)

### Bảng mới (không có dữ liệu legacy)
`Categories`, `Tags`, `PostTags`, `Comments`, `Contacts`, `PremiumPlans`, `Payments`, `Subscriptions`.

### Bảng `Posts` đổi cấu trúc
- **Drop** cột `Tags` (JSON chuỗi cũ).
- **Đổi** `PublishedAt` từ `NOT NULL` sang `DateTime?` (nullable).
- **Thêm** `CategoryId` (default 1, FK `Categories` RESTRICT), `Status` (default `Published` cho dữ liệu cũ; default model `Draft`), `IsPremium`, `ThumbnailUrl`, `SearchTitle`, `SearchExcerpt`, `SearchContent`, `UpdatedAt`, `DeletedAt`, `Version`.
- **CHECK mới**: `CK_Posts_Status_Enum`, `CK_Posts_IsPremium_Bool`, `CK_Posts_Published_Has_Date`, `CK_Posts_Version_Positive`, cùng các CHECK độ dài.
- **Index mới**: `IX_Posts_Status_Date_Id`, `IX_Posts_Author_Updated`, `IX_Posts_Category`.

### Các CHECK và index của Services
`Contacts` (7 CHECK), `PremiumPlans` (3 CHECK + UQ Code), `Payments` (7 CHECK + UQ OrderRef, UQ (UserId, ClientRequestId), `UX_Payments_Success`), `Subscriptions` (1 CHECK + UQ PaymentId).

Chi tiết cột xem mục 1 và `docs/blog/schema.md`, `docs/services/schema.md`; ghi chú gốc của TV3 tại `docs/release/migration-s5.md`.

## 3. Thứ tự migration và backfill bắt buộc khi sinh `DevDiaryV12`

1. Trước `DropColumn("Tags")`, **chụp** dữ liệu thẻ cũ vào bảng tạm để `BlogModule.BackfillAsync` chuyển sang `Tags`/`PostTags`:
   ```sql
   CREATE TABLE "__LegacyPostTags" ("PostId" INTEGER NOT NULL PRIMARY KEY, "TagsJson" TEXT NOT NULL);
   INSERT INTO "__LegacyPostTags" ("PostId", "TagsJson") SELECT "Id", "Tags" FROM "Posts";
   ```
   `__LegacyPostTags` là bảng tạm **không có trong EF model**; `BlogBackfill` tự phát hiện, đọc theo lô 50, gộp biến thể trùng và dừng có lỗi nếu JSON hỏng hoặc `PostId` thiếu. **Chỉ drop bảng tạm sau khi** đã sao lưu, đối chiếu và chạy `backfill` thành công.
2. **Không dùng `RenameColumn("Tags" → "UpdatedAt")`** do EF đoán nhầm; thay bằng `DropColumn("Tags")` và `AddColumn<DateTime>("UpdatedAt", nullable: false)`.
3. `AddColumn<string>("Status", defaultValue: "Published")` (không phải `""`) để không vi phạm `CK_Posts_Status_Enum`. `UPDATE "Posts" SET "UpdatedAt" = "PublishedAt";` **trước khi** CHECK/index được áp dụng.
4. Không giữ `UpdateData` tự sinh trên `Posts` (ghi đè bài mẫu đã sửa) và không `InsertData` cho `Tags`, `PostTags` (trùng seed/backfill). Giữ `InsertData` của `Categories` và `PremiumPlans`.
5. Sau `dotnet ef migrations add DevDiaryV12` và `--task migrate`, chạy `--task backfill` theo thứ tự `IdentityModule` → `BlogModule` → `ServicesModule`; chạy lại lần hai phải **0 thay đổi** (idempotent).

## 4. Dữ liệu legacy cần bảo toàn

| Hạng mục | Hiện trạng | Hướng xử lý trong S5 |
|---|---|---|
| `Posts.Tags` | JSON thẻ trên DB cũ | Chụp vào `__LegacyPostTags`; `BlogBackfill` đọc, gộp biến thể trùng, tạo `Tag`/`PostTag`. Không mất thẻ cũ. |
| `Posts.Status` / `PublishedAt` | Bài cũ không có cột này | `Status='Published'`, `UpdatedAt=PublishedAt`, `DeletedAt=NULL`, `Version=1`, `CategoryId=1`, `IsPremium=0`. |
| `Posts.Author` / `AuthorId` | Email legacy hoặc snapshot cũ | **QA-04 đã hoàn tất ở tầng ứng dụng TV2 (`7eaa70d`)** — không đổi schema. Snapshot hợp lệ giữ nguyên; email legacy ưu tiên `Users.DisplayName` hợp lệ, rồi `Thành viên {id}` / `Thành viên`. `AuthorId` và ownership không đổi. Không đổi tên bài cũ khi user đổi `DisplayName`. |
| `Comments.AuthorName` | Có thể là email legacy | `BlogQueryService` áp dụng cùng chính sách QA-04 khi đọc (không cần đổi schema). |
| `Posts.Search*` / `Comments.SearchBody` | Cột mới | `BlogBackfill` chuẩn hóa từ Title/Excerpt/Content/Body. |
| QA-01 `Users.EmailConfirmed` | Tài khoản legacy | `IdentityBackfill` giữ nguyên; không tự nâng quyền. |
| QA-02 `Users.SearchText` | Migration P5 cũ gán trước backfill; đã sửa trong P5 mới chỉ còn trên code | DB đã chạy P5 cũ chỉ cần `--task backfill` (không chạy lại migration lịch sử). |

## 5. Điều kiện nghiệm thu: fresh DB và upgrade DB

### Fresh DB
- `dotnet ef migrations has-pending-model-changes` → không còn pending.
- `--task migrate` → exit 0, **không suppress** `PendingModelChangesWarning`.
- `CliTaskTests.Migrate_creates_the_schema_then_exits` → PASS (hiện 244/245 Identity chỉ fail đúng test này).
- Đối chiếu 14 bảng, 13 FK, 13 unique index, 30 index, 57 CHECK, seed `Roles=2`, `Categories=1`, `PremiumPlans=1`; `PRAGMA foreign_key_check` rỗng, `PRAGMA integrity_check = ok`.
- Toàn bộ test Identity 245/245, Blog 14/14, Services 70/70; Playwright 69/69; `npm ci`/`lint`/`build`/`audit`/`test:browser` PASS.

### Upgrade DB legacy (bản copy thật)
- Chạy `--task migrate` → `--task backfill` **hai lần** → lần 2 không đổi dữ liệu.
- `integrity_check = ok`, `foreign_key_check` sạch; không mất bài đã sửa, tài khoản legacy, thẻ cũ (`__LegacyPostTags` → `Tags`/`PostTags`), lịch sử thanh toán/liên hệ.
- `scripts/smoke-api.py` PASS toàn bộ (bao gồm MIG-01..MIG-xx, QA-01/02/04); hiện script dừng sớm ở bước `ef has-pending-model-changes`.
- Kiểm chứng QA-04 trên DB có `Posts.Author` dạng email: không lộ `@` ở API danh sách/chi tiết, comment; `AuthorId`/ownership giữ nguyên.

## 6. Kiểm tra integrity, FK, idempotence

```bash
dotnet ef migrations has-pending-model-changes --project backend/WebBlog.Api/WebBlog.Api.csproj --startup-project backend/WebBlog.Api/WebBlog.Api.csproj
ASPNETCORE_ENVIRONMENT=Production ConnectionStrings__BlogDatabase="Data Source=<copy>.db" dotnet backend/WebBlog.Api/bin/Release/net10.0/WebBlog.Api.dll --task migrate
ASPNETCORE_ENVIRONMENT=Production ConnectionStrings__BlogDatabase="Data Source=<copy>.db" dotnet backend/WebBlog.Api/bin/Release/net10.0/WebBlog.Api.dll --task backfill
ASPNETCORE_ENVIRONMENT=Production ConnectionStrings__BlogDatabase="Data Source=<copy>.db" dotnet backend/WebBlog.Api/bin/Release/net10.0/WebBlog.Api.dll --task backfill
python3 scripts/smoke-api.py
```

SQLite: `PRAGMA foreign_key_check;`, `PRAGMA integrity_check;`, đếm `sqlite_master` theo `type='table'` và `sql LIKE '%CHECK%'`.

## 7. Thay đổi schema chưa thống nhất

**Không có.** EF model sau Batch 02 giống hệt baseline `a525e64`; không có cột, bảng, FK, index, CHECK hay seed nào còn tranh chấp giữa TV1/TV2/TV3. QA-04 là thay đổi logic đọc/backfill, không yêu cầu đổi schema.

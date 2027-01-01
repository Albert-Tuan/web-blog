# Bàn giao migration tổng hợp S5 cho TV3

Tài liệu này là **handoff**, không phải migration chính thức. TV3 là owner của `backend/WebBlog.Api/Migrations/` và tự sinh/kiểm chứng migration `DevDiaryV12` (S5) trên code đã ghép đủ TV1 + TV2 + TV3.

## 1. Trạng thái hiện tại

- EF model sau integration: **14 bảng**, **57 CHECK constraints**, seed `Roles=2`, `Categories=1`, `Posts=8`, `Tags=21`, `PostTags=24`, `PremiumPlans=1`.
- Lịch sử migration chính thức vẫn dừng ở 3 file: `20261027075101_InitialCreate`, `20261103063046_AddUsersSessionsAndPostOwnership`, `20261228123905_P5GooglePasswordlessAndExternalLogins`. Snapshot cuối cùng có **21 CHECK** (chỉ phạm vi Identity + legacy Posts).
- `dotnet ef migrations has-pending-model-changes` → **Changes have been made to the model since the last migration**.
- `--task migrate` trên DB mới **FAIL** do `PendingModelChangesWarning` (EF Core 10) trước khi tạo schema. Không suppress warning này.
- `EnsureCreated` (chỉ Testing) tạo đúng 14 bảng, 57 CHECK, `foreign_key_check` sạch; **không** được coi là migration PASS và **không** dùng cho production/upgrade DB legacy.

## 2. Phạm vi model cần S5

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

Chi tiết cột xem `docs/blog/schema.md` và `docs/services/schema.md`; ghi chú gốc của TV3 tại `docs/release/migration-s5.md`.

## 3. Điểm bắt buộc khi sinh `DevDiaryV12`

1. Trước `DropColumn("Tags")`, chụp dữ liệu thẻ cũ vào bảng tạm để `BlogModule.BackfillAsync` chuyển sang `Tags`/`PostTags`:
   ```sql
   CREATE TABLE "__LegacyPostTags" ("PostId" INTEGER NOT NULL PRIMARY KEY, "TagsJson" TEXT NOT NULL);
   INSERT INTO "__LegacyPostTags" ("PostId", "TagsJson") SELECT "Id", "Tags" FROM "Posts";
   ```
2. **Không dùng `RenameColumn("Tags" → "UpdatedAt")`** do EF đoán nhầm; thay bằng `DropColumn("Tags")` và `AddColumn<DateTime>("UpdatedAt", nullable: false)`.
3. `AddColumn<string>("Status", defaultValue: "Published")` (không phải `""`) để không vi phạm `CK_Posts_Status_Enum`. `AddColumn<DateTime>("UpdatedAt")` phải có giá trị hợp lệ trước khi CHECK/index được áp dụng: `UPDATE "Posts" SET "UpdatedAt" = "PublishedAt";`.
4. Không giữ `UpdateData` tự sinh trên `Posts` (ghi đè bài mẫu đã sửa) và không `InsertData` cho `Tags`, `PostTags` (trùng seed/backfill). Giữ `InsertData` của `Categories` và `PremiumPlans`.
5. `BackfillAsync` chạy theo thứ tự: `IdentityModule` → `BlogModule` → `ServicesModule`; chạy lại lần hai phải không đổi dữ liệu (idempotent).

## 4. Dữ liệu legacy cần chuyển đổi

| Hạng mục | Hiện trạng | Hướng xử lý trong S5 |
|---|---|---|
| `Posts.Tags` | JSON thẻ trên DB cũ | Chụp vào `__LegacyPostTags`; `BlogBackfill` đọc, gộp biến thể trùng, tạo `Tag`/`PostTag`. Drop bảng tạm **sau** khi đã sao lưu, đối chiếu và chạy `backfill` thành công. |
| `Posts.Status` / `PublishedAt` | Bài cũ không có cột này | `Status='Published'`, `UpdatedAt=PublishedAt`, `DeletedAt=NULL`, `Version=1`, `CategoryId=1`, `IsPremium=0`. |
| `Posts.Search*` / `SearchBody` | Cột mới | `BlogBackfill` chuẩn hóa từ Title/Excerpt/Content/Body. |
| QA-01 `Users.EmailConfirmed` | Tài khoản legacy | `IdentityBackfill` giữ nguyên; không tự nâng quyền. |
| QA-02 `Users.SearchText` | Migration P5 cũ gán trước backfill; đã sửa trong P5 mới chỉ còn trên code | DB đã chạy P5 cũ chỉ cần `--task backfill` (không chạy lại migration lịch sử). |
| QA-04 `Posts.Author` dạng email | Adult/Blog legacy | **Cần TV2 chỉnh `BlogBackfill.BackfillPostsAsync`**: hiện tại thay bằng `Thành viên {AuthorId}` / `Ban biên tập`, trong khi yêu cầu mới là ưu tiên `Users.DisplayName` công khai rồi mới fallback. Không tự sửa production Blog trong batch này. |

## 5. Tiêu chí nghiệm thu S5 (bắt buộc trên DB thật dạng copy)

- `dotnet ef migrations has-pending-model-changes` → không còn pending.
- `--task migrate` → exit 0, không suppress `PendingModelChangesWarning`.
- `--task backfill` chạy hai lần → lần 2 không đổi dữ liệu; `integrity_check = ok`, `foreign_key_check` sạch.
- Đối chiếu 57 CHECK, 14 bảng, seed và dữ liệu bài đã sửa/tài khoản cũ.
- Kiểm thử `scripts/smoke-api.py` (bao gồm MIG-01..MIG-xx, QA-01/02/04) PASS.

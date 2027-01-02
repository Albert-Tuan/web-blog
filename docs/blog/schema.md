# Schema Blog & Hướng dẫn Backfill / Bàn giao TV3 (v1.2)

Tài liệu này mô tả chi tiết thay đổi schema của module Blog (TV2) sau F0 để TV3 đối chiếu khi tạo migration tích hợp (`S5`). TV2 không tự sinh file trong `backend/WebBlog.Api/Migrations/`.

## 1. Bảng và cột

### `Categories` (`Modules/Blog/Models/Category.cs`, `CategoryConfiguration.cs`)
| Cột | Kiểu C# | SQLite | Null | Default | Ràng buộc / Index |
|---|---|---|---|---|---|
| `Id` | `int` | `INTEGER` | Không | PK AutoIncrement | Seed: `Id=1, Name='Chưa phân loại', NormalizedName='CHƯA PHÂN LOẠI', CreatedAt='2026-12-21T00:00:00Z'` |
| `Name` | `string` | `TEXT` | Không | — | `HasMaxLength(80)`, CHECK `length("Name") BETWEEN 2 AND 80` |
| `NormalizedName` | `string` | `TEXT` | Không | — | `HasMaxLength(160)`, **UNIQUE INDEX**, CHECK `length("NormalizedName") > 0` |
| `Description` | `string` | `TEXT` | Không | `""` | `HasMaxLength(300)`, CHECK `length("Description") <= 300` |
| `CreatedAt` | `DateTime` | `TEXT` | Không | — | UTC converter |
| `Version` | `int` | `INTEGER` | Không | `1` | `IsConcurrencyToken()`, CHECK `typeof("Version")='integer' AND "Version">=1` |

### `Posts` (`Models/Post.cs`, `Modules/Blog/Data/PostMapping.cs`)
- **Đã bỏ:** cột `Tags` (JSON primitive collection cũ).
- **Đã đổi:** `PublishedAt` thành `DateTime?` (nullable UTC).
- **Giữ nguyên & bổ sung:**

| Cột | Kiểu C# | SQLite | Null | Default | Ràng buộc / Index |
|---|---|---|---|---|---|
| `Id` | `int` | `INTEGER` | Không | PK AutoIncrement | Seed giữ nguyên Id 1..8 |
| `Title` | `string` | `TEXT` | Không | — | `HasMaxLength(200)`, CHECK `length(trim("Title")) BETWEEN 1 AND 200` |
| `Excerpt` | `string` | `TEXT` | Không | — | `HasMaxLength(500)`, CHECK `length("Excerpt") <= 500` |
| `Content` | `string` | `TEXT` | Không | — | `HasMaxLength(100000)`, CHECK `length("Content") <= 100000` |
| `AuthorId` | `int?` | `INTEGER` | Có | `null` | FK → `Users(Id)` `ON DELETE SET NULL` |
| `Author` | `string` | `TEXT` | Không | — | `HasMaxLength(254)`, CHECK `length("Author") <= 254` |
| `PublishedAt` | `DateTime?` | `TEXT` | Có | `null` | CHECK `"Status" <> 'Published' OR "PublishedAt" IS NOT NULL` |
| `CategoryId` | `int` | `INTEGER` | Không | `1` | FK → `Categories(Id)` `ON DELETE RESTRICT`, Index `IX_Posts_Category` |
| `Status` | `string` | `TEXT` | Không | `'Draft'` | `HasMaxLength(20)`, CHECK `"Status" IN ('Draft','Published','Hidden')` |
| `IsPremium` | `bool` | `INTEGER` | Không | `0` | CHECK `"IsPremium" IN (0,1)` |
| `ThumbnailUrl` | `string?` | `TEXT` | Có | `null` | `HasMaxLength(500)` |
| `SearchTitle` | `string` | `TEXT` | Không | `""` | `SearchKey.From(Title)` |
| `SearchExcerpt` | `string` | `TEXT` | Không | `""` | `SearchKey.From(Excerpt)` |
| `SearchContent` | `string` | `TEXT` | Không | `""` | `SearchKey.From(ExtractPlainText(Content))` |
| `UpdatedAt` | `DateTime` | `TEXT` | Không | — | UTC converter |
| `DeletedAt` | `DateTime?` | `TEXT` | Có | `null` | UTC converter (xóa mềm) |
| `Version` | `int` | `INTEGER` | Không | `1` | `IsConcurrencyToken()`, CHECK `typeof("Version")='integer' AND "Version">=1` |

**Indexes trên `Posts`:**
- `IX_Posts_Status_Date_Id`: `(Status, PublishedAt, Id)`
- `IX_Posts_Author_Updated`: `(AuthorId, UpdatedAt)`
- `IX_Posts_Category`: `(CategoryId)`

### `Comments` (`Modules/Blog/Models/Comment.cs`, `CommentConfiguration.cs`)
| Cột | Kiểu C# | SQLite | Null | Default | Ràng buộc / Index |
|---|---|---|---|---|---|
| `Id` | `int` | `INTEGER` | Không | PK AutoIncrement | — |
| `PostId` | `int` | `INTEGER` | Không | — | FK → `Posts(Id)` `ON DELETE RESTRICT` |
| `UserId` | `int` | `INTEGER` | Không | — | FK → `Users(Id)` `ON DELETE RESTRICT` |
| `AuthorName` | `string` | `TEXT` | Không | — | `HasMaxLength(80)` |
| `Body` | `string` | `TEXT` | Không | — | `HasMaxLength(2000)`, CHECK `length("Body") BETWEEN 1 AND 2000` |
| `SearchBody` | `string` | `TEXT` | Không | — | `SearchKey.From(Body)` |
| `CreatedAt`, `UpdatedAt` | `DateTime` | `TEXT` | Không | — | UTC converter, CHECK `"UpdatedAt" >= "CreatedAt"` |
| `DeletedAt` | `DateTime?` | `TEXT` | Có | `null` | UTC converter |
| `Version` | `int` | `INTEGER` | Không | `1` | `IsConcurrencyToken()`, CHECK `typeof("Version")='integer' AND "Version">=1` |

**Indexes trên `Comments`:** `(PostId, CreatedAt, Id)` và `(UserId)`.

### `Tags` & `PostTags` (`TagConfiguration.cs`, `PostTagConfiguration.cs`)
- `Tags`: `Id` PK, `Name` `TEXT(40)` CHECK `length("Name") BETWEEN 1 AND 40`, `NormalizedName` `TEXT(80)` UNIQUE CHECK `length("NormalizedName") > 0`.
- `PostTags`: PK `(PostId, TagId)`, `Position` `INTEGER` CHECK `typeof("Position")='integer' AND "Position" BETWEEN 1 AND 10`, UNIQUE `(PostId, Position)`, INDEX `IX_PostTags_Tag_Post` `(TagId, PostId)`.
  - `PostId` FK → `Posts(Id)` `ON DELETE CASCADE`
  - `TagId` FK → `Tags(Id)` `ON DELETE RESTRICT`
- **Seed:** 8 bài viết gốc, 21 thẻ `Tags` (`Id = 1..21`), 24 liên kết `PostTags` (`EnsureCreated` dùng `HasData`).

## 2. Quy trình nâng cấp dữ liệu cũ & bàn giao TV3 (Hợp đồng dữ liệu mục 4)

1. **Bước A–B (TV3 trong migration `S5`):**
   - Trước khi rebuild bảng `Posts` để bỏ cột `Tags`, nếu DB nguồn có cột `Posts.Tags`, sao chép `(Id, Tags)` sang bảng trung gian bền vững `__LegacyPostTags(PostId INTEGER PRIMARY KEY, TagsJson TEXT NOT NULL)`.
   - Khi rebuild `Posts`: giữ nguyên `Id, Title, Excerpt, Content, AuthorId, Author, PublishedAt`, đặt mặc định `CategoryId = 1` (`Categories` phải được tạo & seed `Id = 1` trước khi thêm FK trên `Posts`!), `Status = 'Published'`, `IsPremium = 0`, `UpdatedAt = COALESCE(PublishedAt, CURRENT_TIMESTAMP)`, `Version = 1`.
   - **Lưu ý seed trùng lặp:** Trên DB nâng cấp đã có 8 bài gốc và dữ liệu chuyển từ `__LegacyPostTags`, migration không được `InsertData` đè thêm một bộ `Tags`/`PostTags` trùng nếu `Tags` sẽ do `BlogModule.BackfillAsync` chuyển từ `__LegacyPostTags`.
2. **Bước D (TV2 qua `--task backfill` — `BlogBackfill.RunAsync`):**
   - Phát hiện `__LegacyPostTags` qua `sqlite_master`. Đọc theo `PostId` tăng dần từng lô 50 bài trong transaction:
     - Chuẩn hóa từng phần tử: `NFC → Trim`, độ dài `1..40`, khóa `SearchKey.From`. Gộp trùng trong cùng bài (giữ vị trí đầu), giữ tên hiển thị chung hợp lệ đầu tiên trên bảng `Tags`.
     - Nếu gặp JSON lỗi, phần tử không phải chuỗi, thẻ rỗng/>40 ký tự hoặc >10 thẻ khác nhau → ném lỗi kèm `PostId` và dừng ngay.
     - Nếu bài đã có `PostTags` khớp hệt thứ tự & khóa chuẩn → bỏ qua an toàn (idempotent); nếu khác → dừng để đối chiếu, không ghi đè âm thầm.
   - Chạy backfill chuẩn hóa `Posts` và `Comments` theo lô 100 dòng:
     - Đổi `Author` chứa `@` hoặc rỗng sang `DisplayName` của `AuthorId` nếu còn hợp lệ, nếu không mới dùng `"Thành viên {AuthorId}"` hoặc `"Thành viên"` (chỉ 1 lần, giữ nguyên snapshot công khai sẵn có).
     - Lọc HTML cũ một lần qua `BlogHtmlService` nếu có thẻ/thuộc tính ngoài allowlist.
     - Đồng bộ `SearchTitle`, `SearchExcerpt`, `SearchContent`, `SearchBody`. Không tăng `Version`, không sửa `UpdatedAt` hoặc `PublishedAt`.
   - Chạy lại `--task backfill` lần thứ 2 cho kết quả **0 UPDATE**.
3. **Bước F (TV3):** Sau khi đối chiếu đủ số dòng, TV3 chạy bước dọn `DROP TABLE __LegacyPostTags` trước khi mở traffic (`ready`).

## 3. Rà soát tham chiếu ngoài module (`Du-lieu-v1.2.md` mục 3.4)

Khi TV1/TV3 đồng bộ B1 lên nhánh tích hợp, cần cập nhật các test ngoài phạm vi TV2 dưới đây (TV2 không tự sửa file của thành viên khác):
- `tests/identity/P11AccountStateTests.cs` (dòng 50–54): khởi tạo `new Post { ... }` còn gán `Tags = []`.
- `tests/identity/P12PreservationTests.cs` (dòng 53–57 và dòng 107): khởi tạo `new Post { ..., Tags = [] }` và truy vấn SQL thô `SELECT ..., Tags FROM Posts`.
- `scripts/smoke-api.py`: kiểm tra `GET /api/posts` (đã chuyển sang `PageResult`), `DELETE /api/posts/{id}?version=N`, và trường mới trong `PostResponse`.

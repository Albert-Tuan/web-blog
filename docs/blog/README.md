# Blog module · B0 (Foundation)

Chủ: TV2 · Nhánh: `foundation/blog-b0` · Baseline: `origin/foundation/devdiary-v1` @ `3f393b6`.

B0 dựng nền giao diện và điểm nối module Blog. Không đổi schema, không đổi HTTP API, không tạo migration.

## Điểm nối backend

| Thành phần | Vị trí | Trạng thái B0 |
|---|---|---|
| `PostMapping.Configure(EntityTypeBuilder<Post>)` | `backend/WebBlog.Api/Modules/Blog/Data/PostMapping.cs` | Đã có; **chưa gọi** |
| `BlogModule.Add/Map/BackfillAsync` | `backend/WebBlog.Api/Modules/Blog/BlogModule.cs` | Đã có, đã gọi trong `Program.cs` |
| `IBlogStats` | `backend/WebBlog.Api/Modules/Blog/BlogStats.cs` | Đăng ký scoped |

- `PostMapping` giữ nguyên cấu hình Post cũ (Title 200, Excerpt 500, Content 100000, Author 254, FK AuthorId SetNull, index PublishedAt, conversion UTC, JSON Tags, `SeedPosts.All`). TV1 thay khối post trong `BlogDbContext.OnModelCreating` bằng `PostMapping.Configure(modelBuilder.Entity<Post>())` ở P0.4. Không áp dụng hai lần.
- `BlogStats` ở B0 đếm mọi bài vì chưa có trạng thái/xóa mềm; B1 thay bằng `Published` chưa xóa.
- `BlogModule.BackfillAsync` là no-op ở B0; cài ở B1 theo `docs/blog/schema.md` (chưa có ở B0).

## Route manifest (frontend)

`src/shared/routes.js` gom `src/features/{identity,blog,services}/routes.jsx`, sắp theo `order` rồi `path`.
`App.jsx` render từ manifest, bọc `RequireAuth admin={access === 'admin'}` cho member/admin, layout `admin` khi `layout === 'admin'`, và đặt 404 cuối.

| Path | Access | Layout | Nav | Order |
|---|---|---|---|---|
| `/` | public | site | main | 1 |
| `/blog` | public | site | main | 10 |
| `/tags` | public | site | main | 12 |
| `/blog/:id` | public | site | none | 11 |
| `/blog/new` | member | site | account | 20 |
| `/blog/:id/edit` | member | site | none | 21 |
| `/login` | public | site | none | 10 |
| `/register` | public | site | none | 20 |
| `/account` | member | site | account | 10 |

- `/about`, `/contact` không có trong manifest ở B0: trang vẫn tồn tại nhưng chưa khai báo route, nên hiện 404 cho tới khi TV3 gửi manifest Services. Không giả manifest thay TV3.
- `/` chưa có route `/categories` ở B0 (Spec mục 5 liệt kê, nhưng trang danh mục thuộc B2). Ghi nhận để không hardcode link chết.
- Trùng path được phát hiện bằng `duplicatePaths()` và cảnh báo ở console, không chặn chạy.

## UI dùng chung (`src/shared/index.js`)

| Component | Props |
|---|---|
| `ListToolbar` | `{ query, onChange, filters, sorts }` |
| `Pagination` | `{ page, pageSize, totalItems, totalPages, onPage }` |
| `AsyncState` | `{ loading, error, empty, onRetry, children }` |
| `ConfirmDialog` | `{ open, title, message, onConfirm, onCancel, busy }` |

Biến CSS Spec v1.2 (`--dd-bg`, `--dd-surface`, `--dd-text`, `--dd-primary`, `--dd-gold`, `--dd-danger`, khoảng cách 8/16/24/32, nội dung 1160px, trang đọc 760px) khai báo trong `src/index.css`. Breakpoint 768px; kiểm 375 và 1440px.

## Lệnh kiểm tra

```bash
dotnet build backend/WebBlog.Api
dotnet test tests/blog/Module.Tests.csproj
dotnet test tests/identity/Module.Tests.csproj
dotnet ef migrations has-pending-model-changes --project backend/WebBlog.Api
npm run lint
npm run build
python3 scripts/smoke-api.py
```

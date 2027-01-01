# Blog, Editor & Quản trị nội dung (TV2 · Quốc Nhi)

**Phạm vi:** Giai đoạn B1–B6 trên nền F0 (`DevDiary v1.2`) · Nhánh `feature/blog`.

## 1. Bảng Route Frontend (`src/features/blog/routes.jsx`)

| Path | Access | Layout | Nav | Order | Component | Mô tả |
|---|---|---|---|---|---|---|
| `/` | public | site | main | 1 | `Home` | Trang chủ DevDiary, giới thiệu 4 tính năng, CTA `/blog`, `/blog/new`, `/premium`, `/about`, `/contact`, bài mới |
| `/blog` | public | site | main | 10 | `Blog` | Danh sách bài viết công khai: tìm kiếm, lọc category/tag/Premium, sort, phân trang, URL sync |
| `/categories` | public | site | main | 11 | `CategoriesPage` | Danh sách danh mục kèm số bài công khai, click dẫn `/blog?categoryId=...` |
| `/tags` | public | site | main | 12 | `Tags` | Danh sách thẻ dùng chung kèm số bài công khai, click dẫn `/blog?tag=...` |
| `/blog/:id` | public | site | none | 11 | `PostDetail` | Chi tiết bài viết (toàn văn hoặc preview khóa Premium CTA `/premium`), Prism highlight, bình luận |
| `/blog/new` | member | site | account | 20 | `PostEditor` | Tạo bài viết mới (TinyMCE + fallback HTML, upload ảnh CSRF, chọn danh mục tìm & phân trang) |
| `/blog/:id/edit` | member | site | none | 21 | `PostEditor` | Sửa bài viết (tải `/api/me/posts/{id}` cho tác giả hoặc `/api/admin/posts/{id}` cho Admin, xử lý 409) |
| `/account/posts` | member | site | account | 30 | `AccountPostsPage` | Quản lý bài viết của tôi: lọc status/category/tag/Premium, xem riêng nháp/ẩn, sửa/xóa |
| `/admin/posts` | admin | admin | admin | 30 | `AdminPostsPage` | Quản trị toàn bộ bài viết: xem trước, sửa, ẩn/hiện, bật/tắt Premium, xóa mềm |
| `/admin/categories` | admin | admin | admin | 31 | `AdminCategoriesPage` | Quản trị danh mục: thêm/sửa/xóa (bảo vệ Id=1 và danh mục đang được tham chiếu) |
| `/admin/comments` | admin | admin | admin | 32 | `AdminCommentsPage` | Quản trị bình luận (gồm cả bình luận của bài ẩn), tìm/lọc và xóa có xác nhận |

## 2. Bảng HTTP API (`/api`)

| Endpoint | Quyền | Đầu vào / Query | Kết quả |
|---|---|---|---|
| `GET /api/posts` | Public | `page, pageSize (1..50), search, categoryId, tag, isPremium, sortBy (publishedAt\|title), sortOrder` | `PageResult<PostCardResponse>` |
| `GET /api/posts/{id}` | Public | — | `PostResponse` (`content = null, canReadFull = false` khi khóa Premium) |
| `GET /api/me/posts`, `/api/me/posts/{id}` | Member | `search, status, categoryId, isPremium, tag, sortBy (updatedAt\|title\|publishedAt)` | `PageResult<PostCardResponse>` / `PostResponse` |
| `POST /api/posts` | Member | `PostRequest` (`title, excerpt, content, categoryId, tags[], thumbnailUrl, status`) | `201 PostResponse` |
| `PUT /api/posts/{id}`, `DELETE /api/posts/{id}?version=N` | Owner (không Hidden/Premium) | `PostRequest` (kèm `version`) / `version` | `200 PostResponse` / `204` |
| `GET /api/admin/posts`, `/api/admin/posts/{id}` | AdminOnly | Như `/me/posts` + tìm theo tên tác giả | `PageResult<PostCardResponse>` / `PostResponse` |
| `PUT /api/admin/posts/{id}`, `DELETE /api/admin/posts/{id}?version=N` | AdminOnly | `PostRequest` (giữ `Hidden` nếu bài đang ẩn, không đổi tác giả) | `200 PostResponse` / `204` |
| `PUT /api/admin/posts/{id}/visibility` | AdminOnly | `{ hidden, version }` | `200 PostResponse` / `409` |
| `PUT /api/admin/posts/{id}/premium` | AdminOnly | `{ isPremium, version }` | `200 PostResponse` / `409` |
| `GET /api/categories`, `GET /api/admin/categories` | Public / AdminOnly | `search, hasPosts, sortBy (name\|postCount), sortOrder, page, pageSize` | `PageResult<CategorySummaryDto>` |
| `POST/PUT/DELETE /api/admin/categories` | AdminOnly | `{ name, description, version? }` | `201` / `200` / `204` / `409 category_in_use` |
| `GET /api/tags` | Public | `search, minCount, sortBy (count\|name), sortOrder, page, pageSize` | `PageResult<TagSummaryDto>` |
| `GET /api/posts/{id}/comments` | Public (nếu đọc được bài) | `search, fromDate (UTC), mine, sortBy (createdAt\|updatedAt)` | `PageResult<CommentDto>` (`403` bài khóa, `404` bài ẩn) |
| `POST /api/posts/{id}/comments` | Member (đọc được bài) | `{ body }` | `201 CommentDto` |
| `PUT /api/comments/{id}` | Comment owner | `{ body, version }` | `200 CommentDto` |
| `DELETE /api/comments/{id}?version=N` | Owner hoặc AdminOnly | `version` | `204` |
| `GET /api/admin/comments` | AdminOnly | `search, postId, fromDate (UTC), sortBy, page, pageSize` | `PageResult<CommentDto>` |
| `POST /api/media/images`, `GET /api/media/images/{id}` | Member / Public | Multipart `file` (JPEG/PNG/WebP ≤ 3 MiB) | `201 { id, url }` / ảnh nhị phân (`nosniff`) |

## 3. Câu hỏi trọng tâm khi bảo vệ

### Vì sao phải lọc quyền và điều kiện tìm trước khi đếm (`CountAsync`)?
- Nếu đếm trước rồi mới lọc quyền ở tầng sau (hoặc lọc trên client), `totalItems` và `totalPages` sẽ sai lệch, gây trang thưa/trang rỗng và **lộ sự tồn tại của bài viết bị khóa Premium** (ví dụ: tìm `"KMP"` khi chưa mua Premium vẫn thấy `totalItems = 1` dù không hiện bài!).
- Trong `BlogQueryService.QueryPublicPostsAsync`, chuỗi `Where` áp dụng quyền (`DeletedAt == null`, `Status == Published`, và điều kiện chỉ khớp `SearchContent` khi được phép đọc toàn văn) **trước** `CountAsync` và `Skip/Take`, rồi mới nạp thẻ `PostTags` theo lô ID của trang hiện tại để tránh nhân dòng khi JOIN 1-N.

### Vì sao danh sách (`PostCardResponse`) không chứa `content` hoặc `Search*`?
- Giảm kích thước payload (mỗi bài viết có thể dài tới 100.000 ký tự HTML), không chuyển nội dung bài Premium qua JSON danh sách cho người chưa mua (tránh rò rỉ dữ liệu qua DevTools/Network), và không lộ các cột chuẩn hóa nội bộ (`SearchTitle`, `SearchExcerpt`, `SearchContent`).

### Cách thêm một `sortBy` mới từ UI đến EF Core
1. **Frontend (`ListToolbar` + Page):** Thêm phần tử `{ value: 'newField|desc', label: '...' }` vào mảng `SORTS` (ví dụ trong `src/pages/Blog.jsx`). `useUrlQuery` tự tách `sortBy` và `sortOrder` đưa lên URL.
2. **Backend Query Parse (`BlogQueryService.cs`):** Thêm `'newField'` vào mảng whitelist (`PublicPostSorts` hoặc `ManagePostSorts`); nếu không có trong whitelist sẽ bị từ chối với `400 invalid_query` (chống nối chuỗi SQL).
3. **Backend EF OrderBy (`BlogQueryService.ExecutePostPageAsync`):** Thêm nhánh `("newField", "asc")` và `("newField", _)` vào `switch` trên `IQueryable<Post>`, luôn kèm khóa phụ `.ThenBy(p => p.Id)` / `.ThenByDescending(p => p.Id)` để phân trang ổn định.
4. **Kiểm thử:** Thêm ca kiểm tra vào `tests/blog/PostQueryAndSearchTests.cs` và xác nhận `dotnet test`.

## 4. Lệnh kiểm thử

```bash
# Backend build & xUnit integration tests (B01–B08, XB01–XB06)
dotnet build backend/WebBlog.Api
dotnet test tests/blog/Module.Tests.csproj

# Frontend lint & build
npm run lint
npm run build

# Playwright UI tests (B01–B07, B09, 375px & 1440px)
npx playwright test --config tests/blog/ui/playwright.config.js
```

> Ghi chú môi trường Windows có Smart App Control: chạy backend tests trong WSL2 Ubuntu và đặt `BLOG_HOST_WSL=1` khi chạy Playwright để host `tests/blog/ui/host.js` khởi chạy `WebBlog.Api` qua WSL2.

## 5. Tài liệu & Ảnh minh họa giao diện

- [Schema & Hướng dẫn Backfill / bàn giao TV3](schema.md)
- [Khóa cấu hình Blog](config.md)
- [Sơ đồ kiến trúc, Activity & Sequence](diagrams.md)
- [Slide thuyết trình TV2](slides/DevDiary-TV2-Slides.md)
- [Ghi chú gói phụ thuộc B4 (ngoại lệ phạm vi chờ TV3 chốt)](dependencies.md)
- Ảnh minh họa giao diện (dữ liệu test giả lập `an@example.test`, `chi@example.test`):
  - [Danh sách bài viết Desktop 1440px](screenshots/blog-1440.png)
  - [Danh sách bài viết Mobile 375px](screenshots/blog-375.png)
  - [Trình soạn thảo bài viết 1440px](screenshots/editor-1440.png)
  - [Quản trị bài viết Mobile 375px](screenshots/admin-posts-375.png)

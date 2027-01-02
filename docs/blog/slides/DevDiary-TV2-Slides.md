# Báo cáo & Slide TV2 · Module Blog (DevDiary v1.2)

> Tài liệu trình bày cho Quốc Nhi (TV2) — Blog, Trình soạn thảo, Ảnh minh họa, Bình luận & Quản trị nội dung.

---

## Slide 1: Tổng quan & Vai trò TV2 trong DevDiary
- **Dự án:** DevDiary — Blog nhật ký tự học lập trình nhiều tác giả (ASP.NET Core 10 + EF Core 10 + SQLite + React 19 + Vite).
- **Phạm vi TV2 (Quốc Nhi):**
  - Giao diện nền, Layout (`SiteLayout`, `AdminLayout`), `Header`/`Footer`, Route Collector gom manifest 3 module và 4 UI dùng chung (`ListToolbar`, `Pagination`, `AsyncState`, `ConfirmDialog`).
  - Hệ thống dữ liệu Blog (`Categories`, `Posts`, `Comments`, `Tags`, `PostTags`).
  - Tìm kiếm tiếng Việt chuẩn hóa (`SearchKey.From`), lọc, sắp xếp, phân trang server-side.
  - Trình soạn thảo TinyMCE + fallback HTML, upload ảnh JPEG/PNG/WebP bảo mật, lọc HTML allowlist.
  - Kiểm soát toàn văn bài viết Premium qua `IPremiumReader` và bình luận phân quyền.

---

## Slide 2: Kiến trúc dữ liệu & Chuẩn hóa Thẻ (B1 & B6)
- **Từ JSON cột `Posts.Tags` → 5 bảng chuẩn hóa:**
  - `Categories`: Danh mục bài viết, bảo vệ `Id = 1` ("Chưa phân loại").
  - `Posts`: `PublishedAt` nullable (chỉ đặt UTC ở lần xuất bản đầu), `Status` (`Draft`/`Published`/`Hidden`), `IsPremium`, `Version`, `DeletedAt`, 3 cột `SearchTitle/Excerpt/Content`.
  - `Tags` & `PostTags`: 1 tên hiển thị chung duy nhất theo `NormalizedName`, giữ nguyên thứ tự thẻ `Position = 1..10` riêng từng bài.
  - `Comments`: Bình luận văn bản thuần 1–2000 ký tự, `SearchBody`, xóa mềm, `Version`.
- **Chuyển đổi dữ liệu cũ không mất dữ liệu (`BlogBackfill`):**
  - Đọc `__LegacyPostTags` theo lô 50 bài, chuẩn hóa `NFC → Trim`, phát hiện JSON lỗi/trùng, đối chiếu idempotent (chạy lại lần 2 = 0 UPDATE).

---

## Slide 3: Bảo mật nội dung, Ảnh & Kiểm soát quyền đọc (B2, B4, B5)
- **Quyền đọc toàn văn (`BlogPermissionService`):**
  - Miễn phí / Admin / Tác giả → đọc ngay không cần gọi `IPremiumReader`.
  - Khách → luôn nhận preview (`content = null, canReadFull = false`, CTA `/premium`).
  - User thường đọc bài Premium của người khác → kiểm `activeUntil > nowUtc` (hết hạn ngay tại mốc bằng `nowUtc`); lỗi dịch vụ trả **503**, không mở quyền nhầm.
  - Đặt `Cache-Control: private, no-store` cho phản hồi cá nhân hóa / Premium.
- **Tìm kiếm an toàn (`SearchKey.From`):**
  - `NFC → Trim → ToUpperInvariant → NFC`, giữ dấu tiếng Việt.
  - Chỉ so khớp `SearchContent` khi người gọi có quyền đọc toàn văn bài đó, áp dụng trước `CountAsync`.
- **Lọc HTML & Upload ảnh:**
  - Server dùng `HtmlSanitizer` + DOM allowlist (`p, h2–h4, ul/ol/li, strong, em, blockquote, pre/code language-*, table, a[http/https], img`), loại `<script>`, `<iframe>`, `on*`, `style`, `data:`.
  - Upload ảnh kiểm magic bytes + kích thước giải mã (JPEG/PNG/WebP ≤ 3 MiB), từ chối SVG, lưu tên Guid ngoài thư mục thực thi (`Storage__MediaRoot`).

---

## Slide 4: Giao diện người dùng & Quản trị (B3)
- **Trang công khai:** `/`, `/blog`, `/categories`, `/tags`, `/blog/:id` (Prism tô màu code, bình luận có tìm/lọc/sửa/xóa).
- **Khu vực thành viên:** `/blog/new`, `/blog/:id/edit` (TinyMCE + fallback, cảnh báo chưa lưu, chọn danh mục tìm + tải thêm trang, giữ bản sao khi gặp `409 stale_version`), `/account/posts` (xem riêng nháp/ẩn).
- **Khu vực Admin (`AdminLayout`):**
  - `/admin/posts`: xem trước, sửa (giữ nguyên `Hidden` khi bài đang ẩn), ẩn/hiện, đặt Premium (luồng an toàn Draft → Premium → Publish), xóa mềm.
  - `/admin/categories`: CRUD danh mục, chặn xóa khi đang có bài (`409 category_in_use`).
  - `/admin/comments`: tìm kiếm, lọc theo `postId`/`fromDate`, xóa có xác nhận.
- **Responsive:** Kiểm tra đầy đủ ở **375px** (menu thu gọn, bộ lọc xuống dòng, bảng cuộn ngang) và **1440px**.

---

## Slide 5: Kiểm thử & Giải thích kỹ thuật khi bảo vệ
- **Kiểm thử tự động:**
  - `tests/blog/Module.Tests.csproj` (xUnit + `WebApplicationFactory` + SQLite tạm `EnsureCreated` + `TestPremiumReader` + `IBlogWriteFaultHook`): phủ B01–B08 và XB01–XB06.
  - `tests/blog/ui/` (Playwright Chromium): phủ tạo/sửa/xuất bản bài có ảnh & code, bình luận, quản trị, phân trang 23 bài, nút Back, 375px & 1440px.
- **Điểm nhấn trả lời vấn đáp:**
  1. *Tại sao lọc trước khi đếm?* → Tránh sai `totalItems` và không làm lộ từ khóa nằm trong nội dung bài Premium bị khóa.
  2. *Tại sao danh sách không trả `content`?* → Giảm tải băng thông, tránh lộ nội dung Premium qua API list.
  3. *Cách thêm `sortBy` mới?* → Thêm option ở UI → whitelist trong `BlogQueryService` → nhánh `OrderBy` kèm `.ThenBy(Id)` ổn định.

# Ghi chú gói phụ thuộc B4 (chờ TV3 rà soát & cập nhật `docs/release/dependencies.md`)

Theo mục B4 của `DevDiary-TV2-Blog-v1.2.md`, TV2 đã cài đặt trực tiếp các gói bắt buộc để module Blog và trang đọc/soạn thảo hoạt động đầy đủ:

| Gói | File | Phiên bản | Mục đích |
|---|---|---|---|
| `@tinymce/tinymce-react` | `package.json`, `package-lock.json` | Đã lock trong `package-lock.json` | Trình soạn thảo rich text B4 |
| `prismjs` | `package.json`, `package-lock.json` | Đã lock trong `package-lock.json` | Tô màu khối mã nguồn (`pre/code language-*`) ở `PostDetail` và `PostPreviewModal` |
| `HtmlSanitizer` | `backend/WebBlog.Api/WebBlog.Api.csproj` | `11.0.112` | Lọc HTML đầu vào theo allowlist trên server (AngleSharp) |

- Lưu ý khi chạy `check_scope.py`: 3 tệp cấu hình gói (`package.json`, `package-lock.json`, `backend/WebBlog.Api/WebBlog.Api.csproj`) thuộc quyền quản lý phát hành của TV3; cần được ghi nhận là ngoại lệ phụ thuộc đã cài đặt cho B4 giống tiền lệ gói Google auth ở PR #10.
- `Migrations/` và `BlogDbContext.cs` được giữ nguyên 100% không chỉnh sửa; DB kiểm thử dùng `EnsureCreated` riêng của `tests/blog`.

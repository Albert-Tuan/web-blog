# Cấu hình module Blog (TV2)

Danh sách các khóa cấu hình được Blog sử dụng (đọc qua `IConfiguration` / `IOptions<StorageOptions>` hoặc biến môi trường `VITE_*`). Không lưu secret trong mã nguồn.

| Khóa cấu hình | Phía | Chủ sở hữu gốc | Mô tả | Mặc định khi thiếu |
|---|---|---|---|---|
| `Storage__MediaRoot` (`Storage:MediaRoot`) | Backend | TV3 (`StorageOptions`) | Thư mục lưu ảnh bài viết (`JPEG/PNG/WebP`, tối đa 3 MiB) ngoài thư mục thực thi | `<ContentRoot>/App_Data/media` |
| `VITE_TINYMCE_API_KEY` | Frontend (build/runtime) | TV2 / Cấu hình nhóm | API key TinyMCE Cloud cho `@tinymce/tinymce-react`; khai báo domain deploy trên dashboard TinyMCE | `'no-api-key'` (nếu không tải được script CDN, editor tự chuyển sang textarea đồng bộ kèm thông báo) |
| `VITE_API_BASE_URL` | Frontend | TV3 | Đường dẫn gốc gọi API (`/api` khi dùng proxy hoặc Docker compose) | `http://localhost:5080/api` |

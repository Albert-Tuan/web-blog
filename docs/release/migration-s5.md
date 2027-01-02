# Migration S5 (`DevDiaryV12`)

Tạo bảng cho Blog và Services sau khi ghép ba module: `Categories`, `Tags`, `PostTags`, `Comments`, `Contacts`, `PremiumPlans`, `Payments`, `Subscriptions`, và thêm cột cho `Posts`.

Luôn chạy đủ hai bước, kể cả database mới. Thiếu `backfill` thì bài viết chưa có thẻ và chưa tìm kiếm được:

```bash
dotnet backend/WebBlog.Api/bin/Debug/net10.0/WebBlog.Api.dll --task migrate
dotnet backend/WebBlog.Api/bin/Debug/net10.0/WebBlog.Api.dll --task backfill
```

## Chỗ sửa tay so với bản EF tự sinh

Không sinh lại file này bằng `dotnet ef`, vì sẽ mất các chỗ sau:

1. Cất thẻ cũ vào `__LegacyPostTags` trước khi bỏ cột `Posts.Tags`; `backfill` đọc bảng này để tạo `Tags` và `PostTags`.
2. EF đoán nhầm là đổi tên `Tags` thành `UpdatedAt`. Đã tách thành xóa cột và thêm cột.
3. `Status` của bài cũ là `Published`, `UpdatedAt` bằng `PublishedAt`.
4. Bỏ các lệnh ghi đè 8 bài mẫu và thêm sẵn thẻ, vì bài có thể đã được sửa và thẻ do `backfill` tạo.
5. `Down` báo lỗi: muốn quay lại thì khôi phục bản sao lưu, theo `docs/identity/schema.md`.

## Kết quả thử

Ngày 02/01/2027, `scripts/smoke-api.py` đạt 230 lượt gọi API. Script chạy trên database mới và database nâng cấp từ F0:

- Đủ 14 bảng, 57 ràng buộc CHECK, index và khóa ngoại; `integrity_check` và `foreign_key_check` không lỗi.
- Tài khoản cũ giữ Id và mật khẩu, phiên cũ bị thu hồi.
- Bài cũ giữ nội dung và thẻ. `backfill` chỉ cắt khoảng trắng hai đầu nội dung và thay tác giả là email bằng tên hiển thị (QA-04).
- Chạy lại `migrate` và `backfill` không đổi dữ liệu.

Đã chạy bằng Docker trên máy cá nhân và trên máy chủ ngày 02/01/2027.

## Dọn bảng tạm

Chỉ chạy khi đã sao lưu, `backfill` thành công và đã đối chiếu thẻ, trước khi mở web:

```bash
docker run --rm -v devdiary_data:/data alpine \
  sh -c 'apk add -q sqlite && sqlite3 /data/db/devdiary.db "DROP TABLE __LegacyPostTags;"'
```

Sau đó chạy lại `backfill` một lần để chắc chắn không có gì thay đổi.

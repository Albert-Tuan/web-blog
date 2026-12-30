# Triển khai và lịch trình phát hành

## Lịch trình phần Services

| Bước | Trạng thái | Cần gì để làm tiếp |
|---|---|---|
| S1 Liên hệ | Xong | – |
| S1 Trang Giới thiệu | Chờ | Họ tên, vai trò, mục tiêu và GitHub của ba thành viên; email chung |
| S2 Premium, dashboard | Xong | – |
| S3–S4 Thanh toán, lịch sử | Xong phần code | Thử với VNPAY sandbox thật sau khi có địa chỉ HTTPS |
| S5 Migration `DevDiaryV12` | Chờ | Module Blog của TV2 ghép vào `develop`, đủ 14 bảng |
| S5 Cập nhật `smoke-api.py` | Chờ | Migration và API bài viết mới của TV2 |
| S6 Docker | Có file cấu hình, **chưa build thử image** | Docker Desktop chạy được; đã thử bản publish ở chế độ Production với cấu hình mẫu |
| S6 Đưa lên máy chủ | Chờ | S5 xong, máy chủ Azure, tên miền, SMTP |
| Quay video | Chờ | Website chạy công khai |

Thứ tự: TV1 (P0–P5) vào `develop` → Services vào `develop` → TV2 ghép Blog → S5 migration → tạo máy chủ → deploy → thử VNPAY, mail, Google thật → quay video.

> Nhánh `feature/services` dựa trên phần Identity P0–P5 của TV1 (`review/tv1-p0-p5`). Ngày 31/12/2026, `main` đã được đưa về bản F0 nên không còn phần này. **Không merge `main` vào `feature/services`**: Git sẽ xóa code Identity mà Services đang dùng.

## Sơ đồ

```mermaid
flowchart LR
    K[Trình duyệt] -->|HTTPS| W[web: Caddy + React]
    V[VNPAY] -->|IPN| W
    W -->|/api, /signin-google| A[api: ASP.NET Core]
    A --> D[(volume data: SQLite, ảnh, khóa)]
```

**Vì sao tạo container mới vẫn còn dữ liệu?** Container chỉ chứa chương trình. Database, ảnh và khóa đăng nhập nằm trong volume `data`, tồn tại độc lập với container. Chỉ `docker compose down -v` mới xóa volume, không dùng lệnh này khi cập nhật.

## Chuẩn bị máy chủ

Một máy Linux có Docker Compose, mở cổng 80 và 443, tên miền đã trỏ về IP của máy.

```bash
cp deploy/web.env.example deploy/web.env
cp deploy/production.env.example deploy/production.env
chmod 600 deploy/production.env
```

Điền tên miền và bí mật vào hai file vừa chép. Không đưa hai file này lên Git.

## Chạy lần đầu

> Bước `migrate` chỉ chạy được sau khi S5 có migration cho các bảng mới.

```bash
docker compose config --quiet
docker compose build
docker compose run --rm api --task migrate
docker compose run --rm api --task backfill
docker compose run --rm api --task bootstrap-admin
docker compose up -d
docker compose ps
```

`bootstrap-admin` đọc `BootstrapAdmin__Email` và `BootstrapAdmin__Password`, gửi thư xác minh. Tạo xong thì xóa hai giá trị này khỏi `production.env`.

Kiểm tra từ mạng khác: mở trang chủ, F5 tại `/blog/1`, `https://<tên miền>/api/health/ready`, đăng nhập, `docker compose restart` rồi xem dữ liệu còn không.

## Xem log và sao lưu

```bash
docker compose logs --tail 100 api
# Dừng api để không có ai ghi, rồi nén cả database, ảnh và khóa.
docker compose stop api
docker run --rm -v devdiary_data:/data -v "$PWD/backup:/backup" alpine tar czf /backup/devdiary-$(date +%F-%H%M).tar.gz -C /data .
docker compose start api
```

Chép file trong `backup/` sang máy khác. File này chứa dữ liệu người dùng, không đưa lên Git.

## Cập nhật và quay lại bản cũ

1. Ghi lại commit đang chạy (`git rev-parse HEAD`) và sao lưu như trên.
2. `git pull`, `docker compose build`, `docker compose stop api`, chạy lại `migrate` và `backfill`, rồi `docker compose up -d`.
3. Hỏng thì `docker compose stop api`, `git checkout <commit cũ>`, `docker compose build`, khôi phục bản sao lưu, `docker compose up -d`:

```bash
docker run --rm -v devdiary_data:/data -v "$PWD/backup:/backup" alpine \
  sh -c 'find /data -mindepth 1 -delete && tar xzf /backup/<tên file>.tar.gz -C /data'
```

Lệnh khôi phục xóa dữ liệu hiện tại trong volume, nên chỉ chạy khi chắc chắn file sao lưu dùng được.

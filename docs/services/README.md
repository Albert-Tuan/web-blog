# Services · S0 (F0)

Bản 1.2 · TV3 · Baseline đồng bộ `3f393b6` (`origin/foundation/devdiary-v1`), rồi rebase lên `a7aee6e` (B0 của TV2 đã vào nhánh).

## Đã có ở S0

| Hạng mục | Vị trí | Trạng thái |
|---|---|---|
| `ServicesModule.Add/Map/BackfillAsync/ConfigurePipeline` | `backend/WebBlog.Api/Modules/Services/ServicesModule.cs` | Có; Backfill no-op ở F0 |
| `IPremiumReader` F0 trả `null` | `Modules/Services/PremiumReaderF0.cs` | Có; S2 thay bằng truy vấn thật |
| Health `GET /api/health/live`, `/api/health/ready` | `ServicesModule.Map` | Có; ready 503 khi DB/schema/media chưa đủ |
| Middleware theo thứ tự hợp đồng | `Modules/Services/ServicesPipeline.cs` (`UseContractPipeline`) | Có; Program nối ở P0.4 (TV1) |
| Manifest About/Contact | `src/features/services/routes.jsx` | Có; trỏ hai trang hiện có |
| Bỏ thông báo gửi thành công giả | `src/pages/Contact.jsx` | Có; nút gửi khóa, ghi rõ chưa tích hợp |
| Vite proxy `/api` | `vite.config.js` | Có; giữ hành vi cũ khi chạy trực tiếp |
| Khóa cấu hình mẫu | `.env.example` | Chỉ tên khóa, không secret |
| Test module | `tests/services/` | 10 ca xUnit trên TestServer + SQLite tạm |
| Sửa smoke trình duyệt | `scripts/smoke-browser.mjs` | Chờ `/register`, heading, ô xác nhận, email editable |

## Cấu hình (F0)

| Khóa | Ý nghĩa | Mặc định |
|---|---|---|
| `Storage__MediaRoot` | Thư mục media | `App_Data/media` dưới content root |
| `Storage__KeysRoot` | Khóa DataProtection | Dùng mặc định của framework nếu trống |
| `Proxy__TrustedProxies__0..n` | IP reverse proxy được tin `X-Forwarded-*` | Rỗng = không tin ai |
| `Proxy__ForwardLimit` | Số hop proxy | 1 |
| `PublicOrigin` | Gốc công khai cho link trong mail (TV1 dùng) | – |
| `Cors__AllowedOrigins__0..n` | Origin frontend | `localhost:5173` |

Mail/Google/Payment chỉ ghi tên khóa; giá trị nằm ở môi trường chạy hoặc secret store.

## Chưa làm (chờ)

- Program chưa gọi `ServicesModule.Add/ConfigurePipeline/Map`: TV1 nối ở P0.4. Test của module dựng đúng đoạn pipeline bằng `UseContractPipeline` để kiểm độc lập.
- Chưa có bảng premium/thanh toán/liên hệ; API contacts, `/me/premium` thuộc S1–S4.
- Không tạo migration trong F0.

## Lệnh kiểm

```bash
dotnet build backend/WebBlog.Api
dotnet test tests/services/Services.Tests.csproj
dotnet test tests/identity/Module.Tests.csproj
dotnet test tests/blog/Module.Tests.csproj
dotnet ef migrations has-pending-model-changes --project backend/WebBlog.Api
npm ci && npm run lint && npm run build
npm run test:browser
python3 scripts/smoke-api.py
```

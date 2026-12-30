# Services · S0 đến S4

Bản 1.2 · TV3 · Baseline đồng bộ `3f393b6` (`origin/foundation/devdiary-v1`), rồi rebase lên `a7aee6e` (B0 của TV2 đã vào nhánh).

## Đã có ở S0

| Hạng mục | Vị trí | Trạng thái |
|---|---|---|
| `ServicesModule.Add/Map/BackfillAsync/ConfigurePipeline` | `backend/WebBlog.Api/Modules/Services/ServicesModule.cs` | Có; Backfill no-op ở F0 |
| `IPremiumReader` | `Modules/Services/Services/PremiumReader.cs` | S2 đã thay bản tạm bằng truy vấn thật |
| Health `GET /api/health/live`, `/api/health/ready` | `ServicesModule.Map` | Có; ready 503 khi DB/schema/media chưa đủ |
| Middleware theo thứ tự hợp đồng | `Modules/Services/ServicesPipeline.cs` (`UseContractPipeline`) | Có; Program nối ở P0.4 (TV1) |
| Manifest About/Contact | `src/features/services/routes.jsx` | Có; trỏ hai trang hiện có |
| Bỏ thông báo gửi thành công giả | `src/pages/Contact.jsx` | Có; S1 đã nối API thật |
| Vite proxy `/api` | `vite.config.js` | Có; giữ hành vi cũ khi chạy trực tiếp |
| Khóa cấu hình mẫu | `.env.example` | Chỉ tên khóa, không secret |
| Test module | `tests/services/` | 69 ca xUnit, 5 ca giao diện (Playwright) |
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
| `Contacts__RequestsPerMinute` | Số lần gửi liên hệ mỗi phút theo IP | 5 |
| `Payment__RequestsPerMinute` | Số lần tạo đơn mỗi phút theo IP | 10 |
| `Payment__Vnpay__TmnCode`, `HashSecret`, `BaseUrl`, `ReturnUrl` | Kết nối VNPAY | Thiếu một khóa thì mua Premium trả 503 |
| `Mail__Host`, `Port`, `Username`, `Password`, `From` | SMTP gửi thư xác minh | Thiếu `Host` thì báo "chưa sẵn sàng" |

Mail/Google/Payment chỉ ghi tên khóa; giá trị nằm ở môi trường chạy hoặc secret store.

## S1 · Liên hệ

### Luồng chạy

```
Contact.jsx → servicesApi.sendContact → POST /api/contacts
  → ContactsController → ContactService → bảng Contacts → 201 + mã liên hệ
AdminContactsPage.jsx → GET /api/admin/contacts (tìm, lọc, sắp xếp, phân trang)
  → ContactDialog.jsx → GET /{id}, PUT /{id}/status
```

| Phần | File |
|---|---|
| Model, trạng thái | `Modules/Services/Models/Contact.cs` |
| Cấu hình bảng | `Modules/Services/Data/ContactConfiguration.cs`, mô tả ở [schema.md](schema.md) |
| Dữ liệu vào/ra | `Modules/Services/Contracts/` |
| Nghiệp vụ | `Modules/Services/Services/ContactService.cs` |
| Endpoint | `Modules/Services/Controllers/` |
| Form khách | `src/pages/Contact.jsx`, `src/features/services/FormField.jsx` |
| Trang Admin | `src/features/services/AdminContactsPage.jsx`, `ContactDialog.jsx` |

### API

| Method | Đường dẫn | Quyền | Kết quả |
|---|---|---|---|
| POST | `/api/contacts` | Mọi người | 201 `{ id, status, createdAt }`; 400 theo từng ô; 429 khi gửi quá nhanh |
| GET | `/api/admin/contacts` | Admin | `PageResult`, không kèm nội dung |
| GET | `/api/admin/contacts/{id}` | Admin | Chi tiết có nội dung; 404 |
| PUT | `/api/admin/contacts/{id}/status` | Admin | Gửi `{ status, version }`; 409 `stale_version` hoặc `invalid_status_change` |

- Query danh sách: `page`, `pageSize` (tối đa 50), `search` (tối đa 100 ký tự), `status`, `fromDate`, `toDate` (YYYY-MM-DD theo UTC, tính cả hai đầu), `sortBy` (`createdAt`, `name`, `status`), `sortOrder`. Sai tham số trả 400.
- Trạng thái chỉ đi tới: `New → Read → Resolved` hoặc `New → Resolved`.
- `version` chống hai Admin ghi đè nhau: ai lưu sau với bản cũ sẽ nhận 409, giao diện tự tải lại.
- Tìm kiếm không phân biệt hoa thường nhưng có phân biệt dấu.

### Chạy thử S1 trên máy

Bảng `Contacts` chưa có migration (xem mục dưới), nên chạy thử bằng database tạm ở môi trường `Testing`. PowerShell, từ thư mục gốc; chọn mật khẩu thử 12–128 ký tự:

```powershell
$env:ASPNETCORE_ENVIRONMENT = 'Testing'
$env:ASPNETCORE_URLS = 'http://localhost:5080'
$env:ConnectionStrings__BlogDatabase = "Data Source=$env:TEMP\devdiary-s1.db"
$env:IdentityMail__PublicOrigin = 'http://localhost:5173'
$env:TestingMail__OutboxDir = "$env:TEMP\devdiary-mail"
$env:BootstrapAdmin__Email = 'admin@example.test'
$env:BootstrapAdmin__Password = '<mật khẩu thử>'
dotnet run --project backend/WebBlog.Api --no-launch-profile -- --task ensure-created
dotnet run --project backend/WebBlog.Api --no-launch-profile -- --task bootstrap-admin
dotnet run --project backend/WebBlog.Api --no-launch-profile
```

Terminal khác: `npm ci`, rồi `npm run dev`. Gửi form tại http://localhost:5173/contact. Để vào trang Admin: mở file trong `%TEMP%\devdiary-mail`, mở link xác minh trong đó, đăng nhập tại `/admin/login` rồi vào `/admin/contacts`.

### Khác với slide bài giảng

| Slide | Dự án | Lý do |
|---|---|---|
| SQL Server | SQLite | Hợp đồng chung của nhóm |
| ASP.NET Identity, JWT | Bảng Users riêng, cookie HttpOnly + CSRF | Module Identity của TV1 |
| `fetch` | axios (`src/api/client.js`) | Client chung tự gắn cookie và CSRF |
| `Controllers/`, `Models/`, `Services/` ở gốc | Cùng tên, nằm trong `Modules/Services/` | Mỗi thành viên sửa trong module của mình |

## S2–S4 · Premium, thanh toán, dashboard

### Luồng thanh toán

```mermaid
sequenceDiagram
    participant K as Trình duyệt
    participant A as API
    participant V as VNPAY
    K->>A: POST /api/payments (gói, clientRequestId)
    A->>A: Lưu đơn Pending
    A-->>K: checkoutUrl
    K->>V: Trả tiền
    V->>A: IPN (có chữ ký)
    A->>A: Pending → Paid + thêm kỳ, cùng transaction
    A-->>V: RspCode 00
    V-->>K: Quay về ReturnUrl
    K->>A: GET /api/me/payments/{mã đơn}, hỏi lại mỗi 3 giây
```

**Vì sao Return không mở Premium?** Return đi qua trình duyệt nên khách sửa được URL, và khách có thể đóng tab trước khi quay về. Chỉ IPN do máy chủ VNPAY gọi, có chữ ký HMAC SHA512, mới được ghi nhận.

### Quy tắc

- Giá, số ngày và người mua do server lấy; client chỉ gửi mã gói và `clientRequestId`. Gửi lại cùng mã không tạo đơn mới.
- IPN chỉ được nhận khi đúng chữ ký, merchant, mã đơn, số tiền và cả hai mã kết quả đều `00`. Sai thì không đổi dữ liệu.
- `Paid` và `Failed` là trạng thái cuối. IPN gửi lại trả `02`, không cộng thêm ngày.
- Kỳ mới bắt đầu từ `max(bây giờ, cuối kỳ cũ)`, dài đúng số ngày chốt trong đơn. Hết hạn tự tính theo giờ, không cần tác vụ nền.
- Admin chỉ xem, không có nút tự duyệt đơn.

### API

| Method | Đường dẫn | Quyền |
|---|---|---|
| GET | `/api/premium/plan` | Mọi người |
| GET | `/api/me/premium` | Đã đăng nhập |
| POST | `/api/payments` | User (Admin nhận 403) |
| GET | `/api/me/payments`, `/api/me/payments/{orderRef}` | Chủ đơn; đơn người khác trả 404 |
| GET | `/api/payments/vnpay/ipn`, `/api/payments/vnpay/return` | VNPAY gọi, không cần đăng nhập |
| GET | `/api/admin/dashboard`, `/api/admin/payments`, `/api/admin/payments/{orderRef}` | Admin |

Danh sách đơn dùng chung `ListQuery` với liên hệ; sắp xếp theo `createdAt`, `amountVnd`, `status`; Admin tìm thêm được theo mã người mua.

| Phần | File |
|---|---|
| Nghiệp vụ đơn và kỳ | `Services/PaymentService.cs`, `Services/PremiumReader.cs` |
| Kết nối VNPAY | `Services/VnpayGateway.cs` (đổi cổng: viết class khác theo `IPaymentGateway`) |
| Trang | `PremiumPage`, `PaymentResultPage`, `AccountPaymentsPage`, `AdminPaymentsPage`, `DashboardPage` |
| Dùng lại giữa các trang | `useListPage`, `useApiData`, `ListPage`, `Dialog` |

Triển khai và lịch trình còn lại: [docs/release/README.md](../release/README.md).

## Chưa làm

- **Migration cho bốn bảng của Services: để S5 theo spec.** Trong lúc chờ, `dotnet ef database update`, `--task migrate` và test `CliTaskTests.Migrate_creates_the_schema_then_exits` sẽ báo lỗi vì model có thay đổi chưa có migration. Spec đã lường trước việc này; không bỏ test và không tắt cảnh báo.
- `/about` chưa có hồ sơ ba thành viên: chờ thông tin thật của từng người.
- Email và GitHub ở cuối trang `/contact` vẫn là nội dung cũ, chờ nhóm xác nhận.
- Thanh toán mới kiểm bằng khóa thử và IPN tự ký theo tài liệu VNPAY. **Chưa xác minh với cổng sandbox thật**, vì VNPAY chỉ gọi được IPN tới địa chỉ HTTPS công khai.
- Chưa tự truy vấn đối soát (querydr). Đơn cần kiểm tra được ghi log "Cần đối chiếu đơn …"; tra mã đơn trên trang merchant.
- Gửi mail chưa thử với SMTP thật.

## Lệnh kiểm

```bash
dotnet build backend/WebBlog.Api
dotnet test tests/services/Services.Tests.csproj
dotnet test tests/identity/Module.Tests.csproj
dotnet test tests/blog/Module.Tests.csproj
dotnet ef migrations has-pending-model-changes --project backend/WebBlog.Api
npm ci && npm run lint && npm run build
npx playwright test --config tests/services/ui/playwright.config.js
npm run test:browser
python3 scripts/smoke-api.py
```

Test giao diện cần build API trước. Nếu chưa cài Chromium của Playwright, đặt `PW_CHANNEL=msedge` (PowerShell: `$env:PW_CHANNEL = 'msedge'`) để dùng Edge có sẵn.

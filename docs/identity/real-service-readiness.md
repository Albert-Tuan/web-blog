# TV1 — Real Service Readiness (Google OAuth thật & SMTP thật)

> Tài liệu đọc-only dựa trên source hiện tại tại `origin/develop` (sau PR #16) và worktree
> `fix/tv1-final-polish`. **Chưa có credential thật nào được tạo, ghi vào repo hay kiểm chứng
> với Google/SMTP thật.** Các mục ghi "chưa triển khai" là dependency thuộc TV3.

## 1. Điều kiện cần để chạy website

- .NET SDK 10 (`dotnet`), Node.js + npm cho frontend Vite.
- SQLite (mặc định `Data Source=webblog.db` trong `appsettings.json`) qua
  `ConnectionStrings:BlogDatabase`.
- Frontend Vite chạy cổng 5173; backend ASP.NET Core chạy cổng 5080 (HTTP ở Development).
- Google OAuth thật: cần OAuth Client (Web application) trên Google Cloud Console với
  ClientId/ClientSecret và Redirect URI đúng (mục 3–4).
- Gửi email thật: **chưa có SMTP implementation production** trong repo (mục 6).

## 2. Các biến cấu hình chính xác theo source

Cấu hình đọc qua `IConfiguration` (env dùng `__` thay cho `:`). Không commit giá trị thật;
chỉ ghi tên khóa (xem `.env.example`).

| Khóa | Env var | Nguồn trong source | Mặc định / ghi chú |
|---|---|---|---|
| Google ClientId | `Authentication__Google__ClientId` | `GoogleAuthOptions` section `Authentication:Google` (`GoogleProofEvents.cs`) | Rỗng = chưa cấu hình → `/auth/google/config` trả `enabled:false`, `/start` trả 503 `google_unconfigured` |
| Google ClientSecret | `Authentication__Google__ClientSecret` | Như trên | Như trên; không bao giờ log |
| Redirect URI của handler | — (cố định `/signin-google`) | `IdentityModule.AddGoogle`: `options.CallbackPath = "/signin-google"` | Xem mục 4 |
| `GoogleAuth:SiteOrigin` | `GoogleAuth__SiteOrigin` | `GoogleAuthController.SpaBase` (fallback) | Origin SPA để redirect cuối luồng |
| `IdentityMail:PublicOrigin` | `IdentityMail__PublicOrigin` | `IdentityMailOptions.PublicOrigin`, ưu tiên trước `GoogleAuth:SiteOrigin` | Mặc định `http://localhost:5173`; dùng dựng link `/verify-email#token=…` |
| Backend port | `ASPNETCORE_URLS` / launch profile `http` | `backend/WebBlog.Api/Properties/launchSettings.json` | `http://localhost:5080` |
| Frontend port | `server.port` | `vite.config.js` | `5173` (strictPort) |
| API base (frontend) | `VITE_API_BASE_URL` | `src/api/client.js` | Mặc định `http://localhost:5080/api`; hoặc dùng Vite proxy `/api` |
| Proxy đích dev | `VITE_PROXY_TARGET` | `vite.config.js` | Mặc định `http://localhost:5080` |
| CORS origins | `Cors__AllowedOrigins__0` … | `Program.cs` + `appsettings.json` | Mặc định `http://localhost:5173`, `http://127.0.0.1:5173` |
| DB | `ConnectionStrings__BlogDatabase` | `appsettings.json` | `Data Source=webblog.db` |
| DataProtection keys | `Storage__KeysRoot` | `ServicesModule` (TV3) | Nếu đặt: `PersistKeysToFileSystem` trên volume bền vững |
| Mail (kế hoạch TV3) | `Mail__Host`, `Mail__Port`, `Mail__Username`, `Mail__From` | Chỉ có tên khóa trong `.env.example`; **chưa có code đọc** | Chưa triển khai (mục 6) |
| Test outbox | `TestingMail__OutboxDir` | `OutboxMailSender.ShouldRegister` | Chỉ môi trường `Testing`; production không bao giờ dùng |
| Bootstrap Admin | `BootstrapAdmin__Email`, `BootstrapAdmin__Password`, `BootstrapAdmin__DisplayName` | `BootstrapAdmin.RunAsync` | Email + mật khẩu 12–128 ký tự; tên mặc định "Quản trị viên" |

## 3. Các bước cấu hình Google OAuth local

1. Tạo project trên Google Cloud Console → APIs & Services → Credentials → OAuth client ID
   (loại **Web application**).
2. Thêm **Authorized redirect URI** đúng như mục 4.
3. Đặt biến môi trường cho tiến trình backend (không ghi vào repo):

   ```bash
   export Authentication__Google__ClientId='...apps.googleusercontent.com'
   export Authentication__Google__ClientSecret='...'
   export IdentityMail__PublicOrigin='http://localhost:5173'
   ```

4. Khởi động backend + frontend (mục 7), mở `http://localhost:5173/login`, bấm
   "Tiếp tục với Google". Kiểm tra `GET /api/auth/google/config` trả `{"enabled":true}`.

> Handler dùng scheme riêng `WebBlog.Google`, CallbackPath cố định `/signin-google`,
> scope `openid profile email`. Controller `/api/auth/google/complete` chỉ chấp nhận
> ticket đã xác minh bởi handler (cookie tạm `WebBlog.External`) — không tin
> `subject/email` tự gửi từ client ở production.

## 4. Redirect URI chính xác cho môi trường local

Handler Google ASP.NET Core redirect tới CallbackPath `/signin-google` trên **origin của
backend**. Với backend local `http://localhost:5080`:

```text
http://localhost:5080/signin-google
```

Đây là URI phải đăng ký trong Google Cloud Console cho môi trường local. Khi deploy,
đăng ký thêm origin production tương ứng: `https://<domain-backend>/signin-google`.

Lưu ý: frontend Vite (5173) **không** phải redirect URI; flow hoàn tất bằng redirect
backend → SPA tại `{PublicOrigin}/auth/complete?...` (`GoogleCallbackBridge`).

## 5. Các bước cấu hình email nếu đã có implementation

**Chưa có implementation SMTP production.** Contract đã có sẵn:

- `IMailSender` (`backend/WebBlog.Api/Shared/IMailSender.cs`): `SendVerificationAsync`,
  `SendPasswordChangedAsync`.
- `UnconfiguredMailSender`: ném `MailUnavailableException` → API trả lỗi khôi phục được
  (resend), không giả lập gửi thành công ở production.
- `OutboxMailSender`: chỉ đăng ký khi `ASPNETCORE_ENVIRONMENT=Testing` **và** có
  `TestingMail__OutboxDir`; ghi link xác minh ra file JSON trong thư mục tạm để test đọc token.

Khi TV3 triển khai SMTP: đăng ký implementation thay thế cho `IMailSender` trước
`IdentityModule` (Identity dùng `TryAddSingleton` fallback nên không ghi đè), đọc các khóa
`Mail__*` từ môi trường, và bật bằng cấu hình — không sửa contract.

## 6. Phần phụ thuộc TV3 nếu chưa có SMTP implementation

- [ ] SMTP sender production đăng ký cho `IMailSender` (host/port/username/password/from,
      TLS, timeout) — khóa dự kiến `Mail:Host`, `Mail:Port`, `Mail:Username`, `Mail:From`
      (đã có tên trong `.env.example`, chưa có code).
- [ ] Kiểm chứng SPF/DKIM/DMARC của domain gửi và hộp thư đến thật.
- [ ] Hàng đợi/retry nếu cần (hiện tại lỗi mail sau commit được xử lý bằng đường resend).

Until SMTP ready, đăng ký thường vẫn tạo tài khoản nhưng thư xác minh trả 503
`mail_unavailable` phía server và UI cho phép gửi lại; tài khoản Google-only không phụ thuộc SMTP.

## 7. Quy trình chạy backend và frontend

```bash
# Backend (Development, HTTP localhost:5080 — không UseHttpsRedirection ở Development)
cd backend/WebBlog.Api
dotnet run --launch-profile http
# hoặc: dotnet run --urls http://localhost:5080

# Frontend (cổng 5173, proxy /api -> 5080)
npm ci
npm run dev
```

HTTPS: `ServicesPipeline` chỉ `UseHttpsRedirection` khi **không** phải Development.
Ở production cần reverse proxy/HTTPS thật và đặt `IdentityMail__PublicOrigin` thành
origin HTTPS của SPA; cookie phiên đặt theo scheme thực tế sau proxy tin cậy
(`Proxy:TrustedProxies`, TV3).

Chạy migration + backfill (CLI `--task`, xem `Program.cs`):

```bash
dotnet run --project backend/WebBlog.Api -- --task migrate
dotnet run --project backend/WebBlog.Api -- --task backfill
dotnet run --project backend/WebBlog.Api -- --task bootstrap-admin   # cần BootstrapAdmin__*
```

`bootstrap-admin` chạy lại an toàn: không ghi đè mật khẩu, không nâng quyền, không đánh
dấu đã xác minh; nó gửi thư xác minh cho Admin mới (cần SMTP hoặc dùng resend khi mail sẵn sàng).

## 8. Quy trình kiểm thử đăng ký bằng email thật

Sau khi SMTP có hiệu lực: đăng ký tại `/register` → kiểm tra hộp thư nhận link
`{PublicOrigin}/verify-email#token=…` → xác minh → đăng nhập `/login` → đổi mật khẩu →
nhận thư thông báo đổi mật khẩu. Kiểm tra resend (cooldown 60s) và trường hợp
đăng nhập khi email chưa xác minh (403 `email_unconfirmed` mở luồng gửi lại).

## 9. Quy trình kiểm thử Google OAuth thật

1. `/login` → "Tiếp tục với Google" → chọn tài khoản Google thật (email đã xác minh).
2. Kỳ vọng về `{PublicOrigin}/auth/complete?returnUrl=/account`, phiên đăng nhập được cấp,
   Header hiển thị tên từ Google.
3. Tại `/account`: liên kết/gỡ liên kết Google; gỡ bị chặn nếu là phương thức đăng nhập cuối
   (`last_login_method`).
4. Tài khoản Google-only: đặt mật khẩu lần đầu qua `/account?setup=1`, sau đó đăng xuất và
   đăng nhập lại bằng mật khẩu.
5. Trường hợp lỗi: hủy ủy quyền (`access_denied`) → thông báo thân thiện tiếng Việt, không
   redirect loop; returnUrl ngoài bị chặn về `/account`.

## 10. Quy trình kiểm thử Admin

1. `bootstrap-admin` với `BootstrapAdmin__Email/Password` qua env; xác minh email Admin.
2. `/admin/login` đăng nhập đúng vai trò Admin; tài khoản User bị từ chối 403 tại chỗ.
3. `/admin/users`: tìm kiếm/lọc/sắp xếp/phân trang (đồng bộ URL), chi tiết, sửa hồ sơ,
   khóa/mở khóa, đổi vai trò, xóa mềm, đặt lại mật khẩu Admin (kèm cảnh báo khi mail thất bại).
4. `/admin/roles`: xem vai trò cố định và liên kết "Xem thành viên".

## 11. Checklist nghiệm thu trước hosting

- [ ] Google Cloud: Redirect URI `https://<backend>/signin-google` đã đăng ký; ClientId/Secret
      chỉ nằm trong secret store của host, không trong repo.
- [ ] `IdentityMail__PublicOrigin` = origin HTTPS production của SPA; `GoogleAuth__SiteOrigin`
      thống nhất nếu dùng.
- [ ] CORS chỉ cho phép origin production; `AllowedHosts` gồm domain thật.
- [ ] SMTP production của TV3 đã đăng ký `IMailSender`, test gửi/thông báo đổi mật khẩu thật.
- [ ] `Storage__KeysRoot` trên volume bền vững (DataProtection) để cookie/proof không mất khi restart.
- [ ] Chạy `migrate` rồi `backfill` trên DB production; `bootstrap-admin` một lần rồi gỡ biến mật khẩu.
- [ ] Sao lưu SQLite/volume dữ liệu và kiểm tra khôi phục.
- [ ] Kiểm thử tay: đăng ký email thật, Google thật (login/link/unlink/passwordless+đặt mật khẩu),
      Admin (đủ luồng mục 10), và các viewport mobile đã chụp trong TV1-Final-Polish.zip.
- [ ] QA-02 (`SearchText` trước backfill) và QA-04 (email tác giả legacy công khai) thuộc TV2/TV3 — không phải blocker của tài liệu này, cần chủ sở hữu xử lý trước release công khai.

# Hợp đồng API Identity

Hiện có (F0): `GET /api/auth/csrf`, `POST /api/auth/register` (201 + phiên), `POST /api/auth/login`, `GET /api/auth/me`, `POST /api/auth/logout`. Các endpoint còn lại là **ĐỀ XUẤT** theo I3–I4, chưa có ở HEAD.

Quy ước chung: JSON camelCase; ngày ISO 8601 UTC kết thúc `Z`; lỗi ProblemDetails `{status,title,code?,errors?}`; mọi POST/PUT/DELETE cần CSRF `X-CSRF-TOKEN` (trừ callback Google). `apiError` là thông báo chung.

## Phân biệt F0 và P2 (register)

| Giai đoạn | Request | Response | Cookie | AuthProvider | Smoke |
|---|---|---|---|---|---|
| **F0** (hiện tại) | `{email,password}` | **201** `{id,email,createdAt}` | Set-Cookie phiên 8h | `register` = `authenticate` → `applyUser` + cache | 201 |
| **P2** | `{email,displayName,password}` | **202** `{verificationRequired:true,resendAfterSeconds:60}` | **Không** cookie đăng nhập | `register` **tách khỏi** `applyUser`; không cache user chờ | 202, `me` vẫn 401 |

Khi chuyển P2, `AuthProvider.authenticate` không được dùng chung cho register; `userStorage` không lưu tài khoản chờ. TV3 phải cập nhật cả `smoke-api.py` và `smoke-browser.mjs`. DTO `CurrentUser`/`UserResponse` mở rộng ở P1/P2; `localStorage` cache phải đổi theo.

## Endpoint

Actor: Guest / User / Admin. "Khi nào" = F0, P2, P3…

| Method & URL | Actor | CSRF | Request | Response | Lỗi | Side effect | Khi nào | Consumer |
|---|---|---|---|---|---|---|---|---|
| GET `/api/auth/csrf` | Any | Không | – | 200 `{token}` | – | Cấp cookie antiforgery | F0 | `client.js` |
| POST `/api/auth/register` | Guest | Có | F0 `{email,password}`; P2 `{email,displayName,password}` | 201 (F0) / 202 (P2) | 400 validation, 409 trùng email, 429 | F0: tạo user + phiên; P2: tạo user chờ + token + mail | F0→P2 | `AuthPage` |
| POST `/api/auth/verify-email` | Guest | Có | `{token}` | 204 | 400 `verification_invalid` | Đánh dấu token dùng, xác nhận user cùng transaction | P2 | `/verify-email` |
| POST `/api/auth/resend-verification` | Guest | Có | `{email}` | 202 (luôn cùng thông báo) | 429 | Thu hồi token cũ, gửi mới | P2 | `/register` |
| POST `/api/auth/login` | Guest | Có | `{email,password}` | 200 CurrentUser + cookie | 401 `invalid_credentials`; 403 `email_unconfirmed` | Tạo phiên | F0 (chưa có 403) | `AuthPage` |
| POST `/api/auth/admin-login` | Guest | Có | `{email,password}` | 200 CurrentUser + cookie | 401 `invalid_credentials`; 403 `email_unconfirmed`; 403 `admin_required` | Tạo phiên chỉ khi Admin | P3 | `/admin/login` |
| GET `/api/auth/me` | User | Không | – | 200 CurrentUser | 401 | – | F0 | `AuthProvider` |
| POST `/api/auth/logout` | Any | Có | – | 204 | – | Xóa phiên hiện tại, sign out | F0 | `Account` |
| GET `/api/auth/google/start` | Guest | Không | `audience=site\|admin&returnUrl=` | Challenge redirect | 400 returnUrl sai | Tạo state | P5 | `/login` |
| GET `/api/me/profile` | User | Không | – | 200 profile + version | 401 | – | P3 | `/account` |
| PUT `/api/me/profile` | User | Có | `{displayName,birthYear,address,phoneNumber,version}` | 200 profile | 400; 409 stale | Cập nhật, tăng version | P3 | `/account` |
| PUT `/api/me/password` | User | Có | `{currentPassword,newPassword}` | 204 | 400 sai mật khẩu | Thu hồi mọi phiên, xóa cookie | P3 | `/account/password` |
| GET `/api/admin/users` | Admin | Không | query chung | 200 PageResult | 401/403 | – | P4 | `/admin/users` |
| GET `/api/admin/users/{id}` | Admin | Không | – | 200 chi tiết | 404 | – | P4 | – |
| GET `/api/admin/admins` | Admin | Không | query chung | 200 PageResult (luôn role Admin) | 403 | – | P4 | `/admin/admins` |
| POST `/api/admin/admins` | Admin | Có | `{displayName,email,password}` | 201 Admin chờ | 409 trùng | Tạo user Admin chưa xác nhận + mail | P4 | `/admin/admins` |
| PUT `/api/admin/users/{id}` | Admin | Có | profile + version | 200 user | 409 stale | Cập nhật | P4 | `/admin/users` |
| PUT `/api/admin/users/{id}/active` | Admin | Có | `{isActive,version}` | 200 `AdminUserSummary` | 409 stale/last_admin | Thu hồi phiên | P4 | `/admin/users` |
| PUT `/api/admin/users/{id}/role` | Admin | Có | `{role,version}` | 200 `AdminUserSummary` | 409 stale/last_admin | Thu hồi phiên | P4 | `/admin/users` |
| PUT `/api/admin/admins/{id}/password` | Admin | Có | `{newPassword,version}` | 204 | 409 stale | Thu hồi phiên đích, mail thông báo (không gửi mật khẩu) | P4 | `/admin/admins` |
| DELETE `/api/admin/users/{id}?version=N` | Admin | Có | – | 204 | 409 stale/last_admin | Xóa mềm + thu hồi | P4 | `/admin/users` |
| GET `/api/admin/roles` | Admin | Không | query | 200 `PageResult<RoleSummary>` | 403 | – | P4 | `/admin/roles` |

URL site `/admin/login` (layout site) khác **POST** `/api/auth/admin-login` (API). Trong v1 không có endpoint tạo role tùy ý.

## Đăng nhập và lỗi xác thực (D19)

`POST /api/auth/login` và `/api/auth/admin-login` trả **cùng một** thông báo cho các trường hợp không thể xác thực. Thứ tự kiểm:

1. Chuẩn hóa `NormalizedEmail` = `Trim().ToUpperInvariant()`, tìm user (hoặc dùng dummy hash nếu không thấy).
2. Xác minh mật khẩu. Nếu **sai/không có hash** → dừng, trả lỗi chung. Không tiết lộ email có tồn tại hay không.
3. Chỉ khi mật khẩu đúng: kiểm `DeletedAt`, `IsActive`, `EmailConfirmed` theo bảng dưới.
4. Với admin-login: kiểm role Admin.

| Tình huống | HTTP | `code` | Ghi chú |
|---|---|---|---|
| Sai mật khẩu | 401 | `invalid_credentials` | Cùng title chung |
| Email không tồn tại | 401 | `invalid_credentials` | Cùng title, cùng thời gian phản hồi nhờ dummy hash |
| Tài khoản bị khóa (`IsActive=false`) | 401 | `invalid_credentials` | Cùng thông báo chung |
| Tài khoản đã xóa mềm (`DeletedAt`) | 401 | `invalid_credentials` | Cùng thông báo chung |
| Mật khẩu đúng, email chưa xác nhận | 403 | `email_unconfirmed` | **Chỉ** khi tài khoản hoạt động, chưa xóa |
| User hợp lệ đăng nhập admin | 403 | `admin_required` | Sai vai trò Admin |
| Phiên hết hạn/đã thu hồi vào tài nguyên cần đăng nhập | 401 | `session_invalid` | Middleware từ chối principal |
| Có phiên hợp lệ nhưng thiếu quyền | 403 | `forbidden` | Không đăng xuất |

**Precedence khi nhiều trạng thái bất hợp lệ cùng lúc** (ví dụ bị khóa **và** chưa xác nhận):

1. Sai mật khẩu (hoặc không có user/hash) luôn thắng → 401 `invalid_credentials`.
2. Mật khẩu đúng: `DeletedAt` hoặc `IsActive=false` → 401 `invalid_credentials` (không bao giờ lộ `email_unconfirmed` cho tài khoản không dùng được).
3. Mật khẩu đúng, còn hoạt động, chưa xóa, nhưng `EmailConfirmed=false` → 403 `email_unconfirmed`.
4. Tất cả hợp lệ → xét role cho admin-login (`admin_required`).

Title chung cho 401: `"Email hoặc mật khẩu không đúng."`

## DTO ví dụ

CurrentUser (mở rộng dần; F0 chỉ id/email/createdAt):

```json
{ "id": 101, "email": "an@example.test", "displayName": "An",
  "role": "User", "createdAt": "2026-12-21T00:00:00Z",
  "emailConfirmed": true, "hasPassword": true }
```

Profile có version:

```json
{ "id": 101, "email": "an@example.test", "displayName": "An",
  "birthYear": 2004, "address": "Hà Nội", "phoneNumber": "+84901234567",
  "version": 3 }
```

PageResult:

```json
{ "items": [], "page": 1, "pageSize": 10, "totalItems": 0, "totalPages": 0 }
```

AdminUserSummary (D22, trả bởi `PUT /api/admin/users/{id}/active` và `PUT /api/admin/users/{id}/role`):

```json
{ "id": 101, "displayName": "An", "email": "an@example.test", "role": "User",
  "isActive": true, "emailConfirmed": true, "version": 4,
  "updatedAt": "2026-12-21T00:00:00Z" }
```

Không có `birthYear`, `address`, `phoneNumber` trong response này. Frontend cập nhật đúng dòng đang hiển thị; nếu thay đổi ảnh hưởng filter hoặc tổng số dòng thì refresh danh sách. `GET /api/admin/users/{id}` vẫn trả hồ sơ đầy đủ theo quyền Admin.

RoleSummary (D23):

```json
{ "id": 2, "code": "Admin", "description": "Quản trị viên",
  "isSystem": true, "memberCount": 3 }
```

`memberCount` đếm mọi tài khoản chưa xóa mềm (`DeletedAt IS NULL`), bao gồm tài khoản bị khóa và chưa xác nhận. Không trả danh sách thành viên lồng trong role. Xem thành viên → điều hướng tới `/admin/users?role=Admin`, dùng lại `GET /api/admin/users?role=Admin&page=1&pageSize=10`.

Register P2:

```json
{ "verificationRequired": true, "resendAfterSeconds": 60 }
```

Lỗi:

```json
{ "status": 409, "title": "Email đã được đăng ký." }
{ "status": 409, "title": "Dữ liệu đã thay đổi.", "code": "stale_version" }
{ "status": 409, "title": "Không thể xóa Admin cuối cùng.", "code": "last_admin" }
```

## Query danh sách quản trị (D18)

Áp dụng cho cả ba bảng, sắp xếp ổn định: cột `sortBy` đã chọn rồi khóa duy nhất `Id` **cùng chiều** `sortOrder`.

| Tham số | Quy tắc | users | admins | roles |
|---|---|---|---|---|
| `page` | mặc định 1, ≥1 | ✓ | ✓ | ✓ |
| `pageSize` | mặc định 10, 1–50 | ✓ | ✓ | ✓, hỗ trợ **1** để demo hai role |
| `search` | trim, tối đa 100 ký tự, rỗng thì bỏ | email, tên, số điện thoại | như users | code, mô tả |
| `sortBy` | whitelist từng màn | `createdAt` (mặc định), `displayName`, `email` | như users | `code` (mặc định), `memberCount` |
| `sortOrder` | `asc` / `desc`, mặc định `desc` | ✓ | ✓ | ✓ |
| filter | – | `isActive`, `emailConfirmed`, `role` | cố định role Admin | `code` |

Không dùng tên `sort`/`order`. Tham số ngoài whitelist trả **400**. Search dùng `SearchKey.From`, giữ dấu, không dựa NOCASE của SQLite. Không nối SQL từ tên cột client gửi. Trang vượt tổng trả `items: []`. Đổi filter/search/sort/pageSize quay về trang 1. Mặc định: users/admins `createdAt` desc, roles `code` asc (Spec 1.1).

`SearchText` ở P1.1 chỉ gồm tên và email (`SearchKey.From(DisplayName + " " + Email)`). Tìm theo số điện thoại dùng riêng cột `PhoneNumber` đã chuẩn hóa khi làm P4; chưa đưa số điện thoại vào `SearchText` ở P1.1.

## Email, Google và trường hợp biên

- Xác minh email: token ngẫu nhiên một lần, TTL 30 phút, chỉ hash lưu DB; link `{PublicOrigin}/verify-email#token=...`; tiêu thụ bằng cập nhật có điều kiện còn hiệu lực; chỉ POST đổi trạng thái; mở link hai lần → hướng dẫn login.
- Gửi lại: sau 60 giây, thu hồi token cũ, rate limit theo email + IP; luôn trả 202 để không lộ email tồn tại.
- SMTP lỗi **sau commit**: trả 503 `mail_unavailable` kèm hành động gửi lại; không tạo user thứ hai.
- Google: dùng handler ASP.NET, state/correlation của thư viện; email trùng tài khoản local chưa liên kết → yêu cầu login local rồi liên kết, **không** tự ghép theo email; Admin Google chỉ vào admin nếu đã liên kết đúng Admin.
- Đặt mật khẩu lần đầu: chỉ qua proof server gắn session + subject, hết hạn 5 phút, một lần; không chấp nhận chỉ email.
- Unicode email: `NormalizedEmail` chỉ trim + upper, không NFC; hai dạng NFC/NFD được coi là hai email khác nhau (giới hạn đã biết, xem [schema.md](schema.md)).

Các điểm đã chốt (D22–D26): `PUT /api/admin/users/{id}/active` trả `AdminUserSummary` (không kèm hồ sơ); `/api/admin/roles` trả `RoleSummary` có `memberCount`, không kèm danh sách thành viên. Xem [README](README.md) và [changes.md](../contract/changes.md).

## Phụ thuộc

- **TV3**: MailKit, Google handler, cấu hình `PublicOrigin`/`Mail__*`/`Authentication__Google__*`, migration/snapshot, health endpoint, cập nhật smoke khi register đổi 202.
- **TV2**: nối manifest route, cập nhật `Post.Author`/`PostResponse` khi `ClaimTypes.Name` chuyển sang DisplayName, dùng `src/shared/index.js` cho ba màn quản trị.

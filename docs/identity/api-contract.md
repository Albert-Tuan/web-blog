# Hợp đồng API Identity

Các endpoint dưới đây đã có trong controller P1–P5. Cột giai đoạn cho biết mốc xuất hiện. F0 chỉ phục vụ đối chiếu nâng cấp. Kiểm thử Google dùng provider giả và mail dùng Testing outbox hoặc fake.

JSON dùng camelCase, thời gian UTC có hậu tố `Z`. Lỗi nghiệp vụ thường trả ProblemDetails với `status`, `title`, `code` và có thể có `errors`. Một số 400 trả chuỗi. Trước POST, PUT hoặc DELETE, lấy CSRF từ API và gửi header `X-CSRF-TOKEN` trong cùng phiên trình duyệt.

## Phân biệt F0 và P2 (register)

| Giai đoạn | Request | Response | Cookie | AuthProvider | Smoke |
|---|---|---|---|---|---|
| **F0** (lịch sử) | `{email,password}` | **201** `{id,email,createdAt}` | Set-Cookie phiên 8h | `register` = `authenticate` → `applyUser` + cache | 201 |
| **P2** | `{email,displayName,password}` | **202** `{verificationRequired:true,resendAfterSeconds:60}` | **Không** cookie đăng nhập | `register` **tách khỏi** `applyUser`; không cache user chờ | 202, `me` vẫn 401 |

Kể từ P2, SPA không lưu user chờ xác minh như một phiên đăng nhập. Cả hai smoke dùng luồng xác minh trước login.

## Endpoint

Actor: Guest / User / Admin. "Khi nào" = F0, P2, P3…

| Method & URL | Actor | CSRF | Request | Response | Lỗi | Side effect | Khi nào | Consumer |
|---|---|---|---|---|---|---|---|---|
| GET `/api/auth/csrf` | Any | Không | – | 200 `{token}` | – | Cấp cookie antiforgery | F0 | `client.js` |
| POST `/api/auth/register` | Guest | Có | F0 `{email,password}`; P2 `{email,displayName,password}` | 201 (F0) / 202 (P2) | 400 validation, 409 trùng email, 429, 503 mail_unavailable | F0: tạo user + phiên; P2: tạo user chờ + token + mail | F0→P2 | `AuthPage` |
| POST `/api/auth/verify-email` | Guest | Có | `{token}` | 204 | 400 `verification_invalid` | Đánh dấu token dùng, xác nhận user cùng transaction | P2 | `/verify-email` |
| POST `/api/auth/resend-verification` | Guest | Có | `{email}` | 202 khi được chấp nhận | 429 resend_cooldown, 503 mail_unavailable | Thu hồi token cũ, gửi mới | P2 | `/register` |
| POST `/api/auth/login` | Guest | Có | `{email,password}` | 200 CurrentUser + cookie | 401 `invalid_credentials`; 403 `email_unconfirmed` | Tạo phiên | F0, bổ sung 403 ở P2 | `AuthPage` |
| POST `/api/auth/admin-login` | Guest | Có | `{email,password}` | 200 CurrentUser + cookie | 401 `invalid_credentials`; 403 `email_unconfirmed`; 403 `admin_required` | Tạo phiên chỉ khi Admin | P3 | `/admin/login` |
| GET `/api/auth/me` | User | Không | – | 200 CurrentUser | 401 | – | F0 | `AuthProvider` |
| POST `/api/auth/logout` | Any | Có | – | 204 | – | Xóa phiên hiện tại, sign out | F0 | `Account` |
| GET `/api/auth/google/start` | Guest | Không | `audience=site\|admin&returnUrl=` | Challenge redirect | 400 audience hoặc returnUrl sai, 503 google_unconfigured | Tạo state | P5 | `/login` |
| GET `/api/me/profile` | User | Không | – | 200 profile + version | 401 | – | P3 | `/account` |
| PUT `/api/me/profile` | User | Có | `{displayName,birthYear,address,phoneNumber,version}` | 200 profile | 400; 409 stale | Cập nhật, tăng version | P3 | `/account` |
| PUT `/api/me/password` | User | Có | `{currentPassword,newPassword}` | 204 | 400 invalid_current_password hoặc chưa có mật khẩu | Thu hồi mọi phiên, xóa cookie | P3 | `/account/password` |
| GET `/api/admin/users` | Admin | Không | query chung | 200 PageResult | 401/403 | – | P4 | `/admin/users` |
| GET `/api/admin/users/{id}` | Admin | Không | – | 200 chi tiết | 404 | – | P4 | – |
| GET `/api/admin/admins` | Admin | Không | query chung | 200 PageResult (luôn role Admin) | 403 | – | P4 | `/admin/admins` |
| POST `/api/admin/admins` | Admin | Có | `{displayName,email,password}` | 201 Admin chờ, có thể kèm X-Notification-Warning | 409 duplicate_email | Lưu user và mã xác minh trong cùng giao dịch rồi gửi thư | P4 | `/admin/admins` |
| PUT `/api/admin/users/{id}` | Admin | Có | profile + version | 200 user | 409 stale | Cập nhật | P4 | `/admin/users` |
| PUT `/api/admin/users/{id}/active` | Admin | Có | `{isActive,version}` | 200 `AdminUserSummary` | 409 stale/last_admin | Thu hồi phiên | P4 | `/admin/users` |
| PUT `/api/admin/users/{id}/role` | Admin | Có | `{role,version}` | 200 `AdminUserSummary` | 409 stale/last_admin | Thu hồi phiên | P4 | `/admin/users` |
| PUT `/api/admin/admins/{id}/password` | Admin | Có | `{newPassword,version}` | 204 hoặc 200 kèm cảnh báo | 409 stale_version hoặc self_action | Thu hồi phiên đích, mail thông báo (không gửi mật khẩu) | P4 | `/admin/admins` |
| DELETE `/api/admin/users/{id}?version=N` | Admin | Có | – | 204 | 409 stale/last_admin | Xóa mềm + thu hồi | P4 | `/admin/users` |
| GET `/api/admin/roles` | Admin | Không | query | 200 `PageResult<RoleSummary>` | 403 | – | P4 | `/admin/roles` |

## Google, liên kết và tài khoản chưa có mật khẩu

| Method và URL | Điều kiện | Kết quả và lỗi chính |
|---|---|---|
| GET `/api/auth/google/config` | Công khai | 200 với `enabled` |
| GET `/api/auth/google/complete` | Sau callback của handler | Chuyển hướng về SPA theo kết quả đăng nhập, liên kết hoặc xác minh lại |
| GET `/api/me/google/link` | Có phiên | 200 với linked, hasPassword, canUnlink |
| POST `/api/me/google/link` | Vừa đăng nhập bằng mật khẩu local, chưa đủ 5 phút | 200 với startUrl, 403 reauth_required, 503 google_unconfigured |
| DELETE `/api/me/google/link` | Còn phương thức đăng nhập khác | 204, 404 not_found, 409 last_login_method hoặc 403 forbidden |
| POST `/api/me/password/setup-start` | Có phiên và đã liên kết Google | 200 với startUrl, 400 not_linked hoặc 503 google_unconfigured |
| POST `/api/me/password/setup` | Xác minh lại thành công và gửi newPassword | 204, 400 proof_invalid hoặc setup_failed, 401 session_invalid khi phiên hết hiệu lực |

Callback hoàn tất chỉ chuyển mã lỗi công khai về SPA. Lỗi provider access_denied hoặc cancelled được ánh xạ thành cancelled, lỗi provider khác thành provider_error. Trạng thái không hợp lệ, xác minh hết hạn hoặc subject không khớp có thể trả invalid_state, proof_expired hoặc subject_mismatch. Không đưa thông tin chi tiết của provider hay subject vào URL. Bằng chứng setup phải còn hạn tại thời điểm sử dụng. Đúng mốc hết hạn 5 phút đã bị từ chối.

Sau khi nhận startUrl, SPA chuyển trình duyệt tới URL này. Đăng nhập Google mới có thể tạo tài khoản đã xác minh, không có mật khẩu. Luồng Admin vẫn kiểm tra vai trò. Khi liên kết, hoàn tất callback rồi đọc lại trạng thái. Khi đặt mật khẩu lần đầu, hoàn tất callback, gửi mật khẩu mới trong thời hạn xác minh rồi đăng nhập lại sau 204.

Hai request setup đã qua xác thực có thể có một 204 và một 400 do bằng chứng đã bị tiêu thụ hoặc thao tác không còn hợp lệ. Request mới sau thu hồi phiên trả 401 trước action. Chỉ một lần cập nhật Version được commit.

## Bootstrap và quản trị

Chạy DLL API với `--task bootstrap-admin` sau migrate và backfill, cung cấp [cấu hình bootstrap](README.md). CLI đọc IConfiguration, tạo Admin chờ và gửi thư. Cấu hình thiếu hoặc tác vụ lỗi trả exit 1. Thành công trả 0. Không có endpoint bootstrap công khai. Xác minh trước khi gọi admin-login.

Thao tác quản trị dùng Version của tài khoản đích. Khi gặp 409 stale_version cần đọc lại chi tiết. Thao tác bị cấm trên chính mình trả 409 self_action, bất biến Admin cuối trả 409 last_admin.

### Kết quả gửi thư quản trị sau commit

- Tạo Admin lưu tài khoản chờ cùng một mã xác minh rồi gửi thư. Nếu gửi lỗi, HTTP vẫn là 201 với header `X-Notification-Warning: verification_mail_unavailable`. Sau cooldown, dùng resend để phục hồi. Không tạo lại tài khoản.
- Reset mật khẩu thu hồi mọi phiên của đích. Nếu thông báo thành công, API trả 204. Nếu chỉ thông báo thất bại, API trả 200 với JSON dưới đây. Mật khẩu và Version đã đổi. Đóng hộp thoại, tải lại danh sách, hiển thị cảnh báo và thông báo cho người dùng qua kênh khác. Không retry PUT.

```json
{"passwordChanged":true,"notificationSent":false,"warning":"password_changed_mail_unavailable"}
```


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
| Email không tồn tại | 401 | `invalid_credentials` | Cùng title, có dùng dummy hash. Không bảo đảm thời gian phản hồi bằng nhau |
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

Trường role của UserResponse và ProfileResponse có thể là null. Các trường birthYear, address và phoneNumber của hồ sơ cũng có thể null.

Profile có version:

```json
{ "id": 101, "email": "an@example.test", "displayName": "An",
  "birthYear": 2004, "address": "Hà Nội", "phoneNumber": null,
  "createdAt": "2026-01-02T00:00:00Z", "updatedAt": "2026-01-03T00:00:00Z",
  "role": "User", "emailConfirmed": true, "hasPassword": true, "version": 3 }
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

Ví dụ các phản hồi lỗi độc lập

```jsonl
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
| `sortOrder` | `asc` hoặc `desc` | mặc định `desc` | mặc định `desc` | mặc định `asc` |
| filter | – | `isActive`, `emailConfirmed`, `role` | cố định role Admin | `code` |

Không dùng tên `sort`/`order`. Tham số ngoài whitelist trả **400**. Search dùng `SearchKey.From`, giữ dấu, không dựa NOCASE của SQLite. Không nối SQL từ tên cột client gửi. Trang hợp lệ vượt tổng trả `items: []`. Nếu `(page - 1) * pageSize` vượt Int32.MaxValue hoặc tham số vượt miền số nguyên, trả 400 invalid_query trước khi phân trang. Đổi filter/search/sort/pageSize quay về trang 1. Users và Admins mặc định `createdAt desc`. Roles mặc định `code asc` theo quyết định TL. Với `memberCount` bằng nhau, Id cùng chiều giữ thứ tự ổn định giữa các trang.

`SearchText` ở P1.1 chỉ gồm tên và email (`SearchKey.From(DisplayName + " " + Email)`). Tìm theo số điện thoại dùng riêng cột `PhoneNumber` đã chuẩn hóa khi làm P4; chưa đưa số điện thoại vào `SearchText` ở P1.1.

## Email, Google và trường hợp biên

- Xác minh email: token ngẫu nhiên một lần, TTL 30 phút, chỉ hash lưu DB; link `{PublicOrigin}/verify-email#token=...`; tiêu thụ bằng cập nhật có điều kiện còn hiệu lực; chỉ POST đổi trạng thái; mở link hai lần → hướng dẫn login.
- Gửi lại thường trả 202 cùng nội dung kể cả khi không gửi thư. Tài khoản chờ có yêu cầu gần nhất trong 60 giây có thể nhận 429 `resend_cooldown`. Policy theo IP cũng có thể trả 429.
- Nếu sender lỗi sau commit đăng ký, API trả 503 `mail_unavailable`. Giữ tài khoản chờ và dùng gửi lại sau cooldown. Đây là hành vi với sender lỗi, chưa nghiệm thu SMTP thật.
- Google: dùng handler ASP.NET, state/correlation của thư viện; email trùng tài khoản local chưa liên kết → yêu cầu login local rồi liên kết, **không** tự ghép theo email; Admin Google chỉ vào admin nếu đã liên kết đúng Admin.
- Đặt mật khẩu lần đầu: chỉ qua proof server gắn session + subject, hết hạn 5 phút, một lần; không chấp nhận chỉ email.
- Unicode email: `NormalizedEmail` chỉ trim + upper, không NFC; hai dạng NFC/NFD được coi là hai email khác nhau (giới hạn đã biết, xem [schema.md](schema.md)).

Các điểm đã chốt (D22–D26): `PUT /api/admin/users/{id}/active` trả `AdminUserSummary` (không kèm hồ sơ); `/api/admin/roles` trả `RoleSummary` có `memberCount`, không kèm danh sách thành viên. Xem [README](README.md) và [changes.md](../contract/changes.md).

## Phụ thuộc

- TV3 phụ trách hạ tầng mail, cấu hình triển khai, migration, snapshot và health. Handler Google đã được đăng ký trong IdentityModule. Xem [cấu hình](README.md).
- TV2 dùng tên công khai khi tạo bài và kiểm quyền theo AuthorId. QA-04 chưa có phương án xử lý dữ liệu lịch sử được duyệt.

# Hợp đồng frontend

Trạng thái: **contract đã quy định**; phần TV1 đã có một phần ở F0.

## Route manifest

Mỗi module export named `routes` (mảng object, phần tử chứa component chứ không phải JSX đã render):

```jsx
export const routes = [
  { path: '/admin/posts', Component: AdminPosts, access: 'admin',
    layout: 'admin', label: 'Bài viết', nav: 'admin', order: 30 }
]
```

| Trường | Giá trị | Ý nghĩa |
|---|---|---|
| `path` | tuyệt đối | Không trùng giữa các module |
| `Component` | React component | Phần tử, không phải JSX |
| `access` | `public` / `member` / `admin` | TV2 bọc member/admin bằng `<RequireAuth admin={access === 'admin'}>` |
| `layout` | `site` / `admin` | `/admin/login` dùng `site` |
| `label` | tiếng Việt | Hiển thị menu |
| `nav` | `main` / `account` / `admin` / `none` | Nhóm menu |
| `order` | số | Tăng dần rồi theo path |

- TV2 đọc manifest trong `App.jsx` và đặt route 404 cuối cùng. TV1 không sửa `App.jsx`.
- Manifest của TV1 (đã có): `src/features/identity/routes.jsx` với `/login`, `/register`, `/account`. `Component` là component thuần (ví dụ `Account`), không tự bọc `RequireAuth`; TV2 bọc theo `access`.
- F0 chưa nối manifest nên TV2 vẫn khai báo route trực tiếp trong `App.jsx` (đã có `/account` bọc `RequireAuth`).

## Chuyển hướng sau đăng nhập (F0)

- Khách vào trang member → `/login` với `state.from = pathname + search`.
- Sau đăng nhập, `AuthPage` chỉ nhận `from` nội bộ: bắt đầu bằng `/`, không `//`, không `\`, không quay lại `/login` hay `/register`; ngược lại về `/account`.
- `/admin/login` chỉ là mục tiêu khi đã có route (P3). 403 hiện tại chỗ, không lặp redirect.

## `useAuth` (TV1 giữ)

Named export từ `src/auth/AuthContext.js`:

```js
{ user, status, error, refresh, login, register, logout, isAuthenticated }
```

- `status`: `loading` / `anonymous` / `authenticated` / `error`.
- `user`: `null` hoặc `{ id, email, displayName, role, createdAt, emailConfirmed, hasPassword }`.
- P2/P3: `POST /api/auth/register` trả 202 `{ verificationRequired, resendAfterSeconds }` và **không** cấp phiên; `POST /api/auth/verify-email` dùng `{ token }` (204), `POST /api/auth/resend-verification` dùng `{ email }` (202, cooldown 429).
- P3: `POST /api/auth/admin-login` đòi role Admin sau xác minh; `GET/PUT /api/me/profile` (Version optimistic concurrency, 409 `stale_version`); `PUT /api/me/password` (204, thu hồi mọi phiên).
- F0: tài khoản cũ có thể chỉ có `id, email, createdAt`; UI hiển thị tên "Thành viên" và role User.
- UI không suy quyền từ localStorage/cache. Khi mạng lỗi, `status = error`, không cấp quyền.
- `GET /api/auth/me` không chứa Premium.

## `RequireAuth`

Default export từ `src/auth/RequireAuth.jsx`:

```jsx
<RequireAuth admin={false}>{children}</RequireAuth>
```

- `loading` / `error`: hiện trạng thái, có nút thử lại.
- Chưa đăng nhập: route member → `<Navigate to="/login" state={{ from: pathname + search }} />`;
  route admin → `<Navigate to="/admin/login" state={{ from: pathname + search }} />`. Không lặp redirect.
- `admin` và role không phải Admin: hiện 403 tại chỗ, không lặp redirect.
- Chỉ chấp nhận `returnUrl` nội bộ (bắt đầu bằng `/`, không `//`, không `\`, không quay lại login/register).

## Thông báo lỗi HTTP (`apiError`)

`src/api/client.js` giữ `withCredentials`, interceptor CSRF (lấy token mới trước mọi POST/PUT/PATCH/DELETE) và sự kiện `webblog:unauthorized` khi **401 ngoài `/auth/`** (không tự chuyển hướng mọi lỗi; 403 không đăng xuất). `apiError` là thông báo chung theo ProblemDetails, không gắn câu riêng của bài viết:

| Status | Thông báo |
|---|---|
| có `errors` | Nối các lỗi theo trường |
| 400 | `title` hoặc dữ liệu không hợp lệ |
| 401 | `title` hoặc cần đăng nhập |
| 403 | `title` hoặc không có quyền |
| 404 | `title` hoặc không tìm thấy |
| 409 | `title` hoặc dữ liệu đã đổi/trùng |
| 429 | Thử quá nhiều lần |
| 503 | `title` hoặc dịch vụ gián đoạn |
| không có response | Không kết nối được API |

## UI chung (TV2 cung cấp)

Named export từ `src/shared/index.js`:

```js
ListToolbar({ query, onChange, filters, sorts })
Pagination({ page, pageSize, totalItems, totalPages, onPage })
AsyncState({ loading, error, empty, onRetry, children })
ConfirmDialog({ open, title, message, onConfirm, onCancel, busy })
```

- `filters`: `[{ key, label, options: [{ value, label }] }]`; `sorts`: `[{ value, label }]`.
- `onChange(patch)` nhận object các trường đổi; `onPage(n)` nhận số.

Biến CSS do TV2 khai báo: `--dd-bg #F8F5EE`, `--dd-surface #FFFDF8`, `--dd-text #292923`, `--dd-primary #315C4A`, `--dd-gold #D4A437`, `--dd-danger #B94B48`.

## Quy ước query danh sách

- `page` mặc định 1, `pageSize` mặc định 10 (1–50), `search` trim tối đa 100 ký tự, `sortOrder` asc/desc.
- `sortBy` theo whitelist của từng màn; không nối SQL từ tên cột client gửi.
- Lọc là AND, tìm là OR trên các trường cho phép. Sort theo cột rồi khóa duy nhất cùng chiều.
- Áp quyền trước, lọc, đếm, sort, Skip/Take rồi chiếu DTO.
- Đổi filter/search/sort/pageSize quay về trang 1, debounce 300ms, hủy request cũ.
- Trang vượt tổng trả `items` rỗng; UI quay về trang hợp lệ.

## Trạng thái UI

Mỗi trang chi tiết phân biệt loading, lỗi, rỗng, 404 và thiếu quyền. Không báo thành công trước khi API xác nhận.

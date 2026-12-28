# Identity & Access (TV1) · Bộ thiết kế

## Vị trí triển khai (D28)

P1.0/P1.1 triển khai sớm trên worktree `work/tv1-p1` (D28), không chờ F0 toàn nhóm. Worktree này **chỉ để phát triển sớm và review**; `feature/identity` và nghiệm thu tích hợp vẫn chờ SHA F0 trên `develop` như dòng dưới. Ba mốc tách riêng: mốc gốc (`f19da53`), mốc hợp đồng (`912b2c5`), mốc nghiệm thu F0 (chưa xác nhận). Không merge P1 vào nhánh Foundation.

Entity mới nằm trong `Modules/Identity/Models` và `Modules/Identity/Data`; `AppUser`, `AuthSession` giữ ở `Models/` cũ.

Tài liệu này là điểm vào cho phần Identity của DevDiary. Nó mô tả **hiện trạng đã merge**, **đích theo Spec TV1 v1.1** và **phụ thuộc giữa TV1/TV2/TV3**. Mọi tuyên bố đều ghi rõ mức chứng cứ:

- **ĐÃ CÓ Ở HEAD** (`186a9f9`): có trong source đã merge.
- **ĐÃ CHỐT**: đặc tả 1.1 hoặc Technical Leader đã quy định.
- **ĐỀ XUẤT**: thiết kế trong tài liệu này, cần TL xác nhận.
- **CHỜ KIỂM THỬ**: đã thiết kế nhưng chưa có ca test chạy được.

## Mục lục

| Tệp | Nội dung | Chủ |
|---|---|---|
| [schema.md](schema.md) | ERD, bảng cột, ràng buộc, Version, xóa mềm, kế hoạch nâng cấp | TV1 |
| [session-rbac.md](session-rbac.md) | Quyền Guest/User/Admin, vòng đời phiên, sequence, quy tắc Admin cuối | TV1 |
| [api-contract.md](api-contract.md) | Toàn bộ endpoint/màn hình I3–I4, DTO, lỗi, pha F0/P1/P2 | TV1 |
| [migration-handoff.md](migration-handoff.md) | Hướng dẫn cho TV3: thứ tự nâng cấp, backup, backfill chạy lại, truy vấn kiểm chứng | TV1 viết, TV3 thực thi |
| [test-plan.md](test-plan.md) | Ánh xạ F03/F04/F09/F10, I01–I09, G01–G09 đến từng ca | TV1 |

Liên quan: [hợp đồng chung](../contract/README.md) · [SearchKey](../contract/backend-contract.md#searchkey) · [thay đổi hợp đồng](../contract/changes.md).

## Các lượt P1–P6

| Lượt | Điều kiện vào | Đầu ra | Người review | Phạm vi |
|---|---|---|---|---|
| P1 | F0 được nghiệm thu trên `develop`, có SHA | Model, phiên, phân quyền, tài liệu schema | TL + TV2/TV3 đọc | Schema/RBAC/session |
| P2 | P1 được review | Đăng ký 202, xác nhận email, bootstrap Admin | TL | Mail, token, CLI |
| P3 | P2 được review | Login site/admin, hồ sơ, đổi mật khẩu | TL | Auth API + UI |
| P4 | P3 được review | Quản trị users/admins/roles | TL | Admin API + UI |
| P5 | P4 được review | Google, liên kết, đặt mật khẩu lần đầu | TL | OAuth + linking |
| P6 | P1–P5 rà soát | Bằng chứng I01–I09, bàn giao | TL + cả nhóm | Nghiệm thu |

**P0.4 khác P1**: P0.4 chỉ ghép hook thật (`IdentityModule`/`BlogModule`/`ServicesModule`) sau khi các phần F0 đã có; P1 mới bắt đầu trên nhánh tính năng từ mốc `develop` đã nghiệm thu. Trong lượt này không làm cả hai.

## Diff từ hiện tại đến đích

Đối chiếu các file thực tế tại HEAD. Cột "Đích" lấy từ đặc tả; cột "Phần TV1" chỉ nêu file TV1 sở hữu.

| Khu vực | Hiện tại (HEAD) | Đích (I1–I4) | Phần TV1 phải làm |
|---|---|---|---|
| `Models/AppUser.cs` | `Id, Email, NormalizedEmail, PasswordHash (string), CreatedAt` | Thêm `DisplayName, BirthYear?, Address?, PhoneNumber?, RoleId, IsActive, EmailConfirmed, DeletedAt?, UpdatedAt, Version, SearchText`; `PasswordHash string?` | P1 |
| `Models/AuthSession.cs` | `Id string(32), UserId, ExpiresAt` | Giữ; index `UserId` đã có trong snapshot | Không thêm index trùng |
| `Data/BlogDbContext.cs` | User: Email/NormalizedEmail required 254, unique NormalizedEmail, PasswordHash required, CreatedAt chuyển UTC; Post.AuthorId `SetNull`; Session cascade | Thêm cấu hình Role, ExternalLogin, EmailVerification; `PasswordHash` nullable; Version concurrency token; SearchText | P1 |
| `Controllers/AuthController.cs` | Register 201 + phiên; login; me; logout; `StartSession` xóa phiên hết hạn hoặc phiên trước, tạo Guid, 8 giờ | Register 202 không phiên (P2); login xét trạng thái; verify/resend; admin-login; profile/password (P3) | P2–P3 |
| `Auth/SessionCookieEvents.cs` | Chỉ kiểm `session_id`, `userId`, `ExpiresAt` | Kiểm thêm `IsActive`, `DeletedAt`, `EmailConfirmed`; dựng lại principal mỗi request | P1 |
| `Auth/ValidateCsrfFilter.cs` | Validate antiforgery cho mọi method khác GET/HEAD/OPTIONS | Giữ | Không đổi |
| `Modules/Identity/CurrentActor.cs` | Từ principal; tên trung tính; `IsInRole("Admin")` | Từ principal đã xác minh, role từ DB | P1 |
| `Modules/Identity/IdentityStats.cs` | Trả 0 | Đếm user xác nhận + hoạt động | P1 |
| `src/auth/AuthProvider.jsx` | `register` dùng chung `authenticate` → `applyUser` + cache | Tách register khỏi `applyUser` ở P2 | P2 |
| `src/auth/RequireAuth.jsx` | Member guard + 403 khi thiếu Admin | Giữ | Không đổi |
| `src/pages/AuthPage.jsx` | Form login/register, redirect `state.from` nội bộ | Thêm trạng thái chờ xác nhận, đếm ngược gửi lại (P2) | P2 |
| `src/pages/Account.jsx` | Email, id, ngày đăng ký, logout | Hồ sơ, vai trò, link đổi mật khẩu (P3) | P3 |
| `src/api/client.js` | CSRF interceptor; 401 ngoài `/auth/` phát event | Giữ | Không đổi |
| `tests/identity/` | 19 ca xUnit, Playwright 10 ca, `http_checks.py` | Bổ sung ca P1–P5 theo [test-plan.md](test-plan.md) | P1+ |
| `scripts/smoke-api.py`, `scripts/smoke-browser.mjs` | 201 cũ; browser smoke lỗi đã biết | Phải đổi khi register sang 202 | **TV3**, không sửa |

## Ai tiêu thụ `ClaimTypes.Name` và `AuthSession`

Đọc code TV2/TV3 để hiểu phụ thuộc (không sửa):

- `backend/WebBlog.Api/Controllers/PostsController.cs:33` tạo bài với `Author = User.Identity!.Name!` → hiện là **email**. Khi TV1 đổi `Name` sang `DisplayName`, `Post.Author` sẽ thành tên công khai. TV2 sở hữu `Post.Author`/`PostResponse` và phải cập nhật đồng bộ; TV1 không sửa.
- `PostsController.cs:62` dùng `ClaimTypes.NameIdentifier` để lấy `CurrentUserId` → giữ nguyên kiểu `int` id.
- `AuthController.cs` (`Me`, `Logout`, `StartSession`) và `SessionCookieEvents.cs` là hai nơi đọc `session_id`; `AuthSession` chỉ được truy cập qua `BlogDbContext.AuthSessions`.
- `src/auth/userStorage.js` cache `{id,email,createdAt}` ở `localStorage`; `RequireAuth.jsx` đọc `user?.role` để xét Admin.

## Danh sách file TV1 dự kiến sửa ở từng lượt sau

Chỉ liệt kê, không thực hiện trong lượt này.

| Lượt | File |
|---|---|
| P1 | `Models/AppUser.cs`, `Models/AuthSession.cs` (chỉ đọc index), `Modules/Identity/Models/{Role,ExternalLogin,EmailVerification}.cs` (mới), `Modules/Identity/Data/*Configuration.cs` (mới), `Data/BlogDbContext.cs`, `Modules/Identity/*` (CurrentActor, IdentityStats), `tests/identity/*` |
| P2 | `Controllers/AuthController.cs`, `Contracts/*`, `Modules/Identity/IdentityModule.cs` (bootstrap), `src/auth/AuthProvider.jsx`, `src/pages/AuthPage.jsx`, `src/api/auth.js`, `tests/identity/*` |
| P3 | `Controllers/AuthController.cs`, `Controllers/MeController.cs` (mới), `src/pages/Account.jsx`, `src/pages/AuthPage.jsx`, `tests/identity/*` |
| P4 | `Controllers/AdminUsersController.cs`, `AdminRolesController.cs` (mới), `src/features/identity/admin/**`, `tests/identity/*` |
| P5 | `Auth/Google*`, `Controllers/AuthController.cs`, `Controllers/MeController.cs`, `src/pages/*`, `tests/identity/*` |

## Phụ thuộc ngoài TV1

Xem [migration-handoff.md](migration-handoff.md) cho TV3 và [api-contract.md](api-contract.md#phụ-thuộc) cho TV2.

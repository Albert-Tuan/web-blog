# Nhật ký thay đổi hợp đồng

Mọi thay đổi thêm field tùy chọn, đổi status code, đổi chữ ký đều ghi ở đây. TV1 là chủ file; chủ module liên quan phải đồng ý trước.

## P1.6 (23/12/2026) · CHECK constraint, role whitelist, UTC

- Thêm 21 CHECK constraint cho 5 bảng Identity (10 Users, 3 Roles, 1 AuthSessions, 2 ExternalLogins, 5 EmailVerifications) bằng EF Fluent API; danh sách đầy đủ ở [schema.md](../identity/schema.md).
- `SessionValidator.ResolvedRole`: whitelist đúng `User`/`Admin`; role khác không còn được cấp claim (trước đây claim nguyên role code).
- Không đổi Shared contract, endpoint, status code, DTO hay migration. AdminUserSummary/RoleSummary (D22/D23) vẫn thuộc TV1 ở P4.

## P1.5 (22/12/2026) · transaction quản trị tài khoản (D21)

- Thêm `Modules/Identity/WriteTransaction.cs` (`WriteTransaction`, `WriteTransactionOptions`, `DatabaseBusyException`, `DatabaseLockedException`, `WriteCommitException`) và `Modules/Identity/AdminAccountService.cs` (+ `AdminOperationResult`, `AdminOperationError`).
- Mỗi thao tác chạy `BEGIN IMMEDIATE` trên scope/DbContext/connection riêng từng lượt thử; chỉ retry `SQLITE_BUSY` (mã chính 5); không retry `SQLITE_LOCKED`, cancellation, lỗi nghiệp vụ hay commit không xác định.
- Lỗi miền (mapping HTTP dự kiến cho P4): `session_invalid` 401, `forbidden` 403, `not_found` 404, `stale_version` 409, `last_admin` 409, `self_action` 409, `database_busy` 503, `database_locked` 503.
- Không đổi Shared contract, `Program.cs`, `AuthController`, entity, mapping hay migration. Không có endpoint production ở lượt này.
- Test mới P15-01..31 (P15ReviewTests bổ sung ở P1.5-R1).
- Ownership: `AdminUserSummary` và `RoleSummary` (D22/D23) thuộc TV1 tại P4; TV3 sở hữu migration/snapshot và smoke chung.
- P1.5-R1: `InvalidRole` là lỗi miền mới của `SetRoleAsync` (dự kiến HTTP 400 `invalid_role` ở P4), không đổi Shared contract.

## P1.4 (21/12/2026) · principal từ DB, tên công khai và role

- `SessionCookieEvents`/`SessionValidator`: mỗi request có cookie được xác minh bằng **một truy vấn** (session_id, chủ phiên, `ExpiresAt > now`, `IsActive`, `DeletedAt IS NULL`, `EmailConfirmed`, `DisplayName`, `Roles.Code`) và **principal được dựng lại từ DB**. Không gia hạn ticket hay hạn phiên (`ShouldRenew = false`, `AllowRefresh = false`, hạn tuyệt đối 8 giờ giữ nguyên).
- **Đổi ý nghĩa `ClaimTypes.Name`:** từ email sang tên hiển thị công khai; tên trống hoặc giống email dùng `Thành viên {id}`. `NameIdentifier` và `session_id` giữ nguyên.
- **Claim `ClaimTypes.Role`:** lấy đúng `Roles.Code` từ DB. Admin chỉ khi tài khoản `IsActive`, `DeletedAt IS NULL` và `EmailConfirmed = true`; Admin chưa xác nhận không nhận claim Admin và không bị gán role khác. User (kể cả chưa xác nhận ở P1) giữ claim `User`. P1 vẫn cho user thường chưa xác nhận dùng phiên; P2 mới chặn đăng nhập chung.
- `IdentityStats.ActiveUsersAsync`: đếm `IsActive && EmailConfirmed && DeletedAt == null` (cả User và Admin), khác `memberCount` ở P4.
- `UserResponse` **không đổi** (vẫn `id, email, createdAt`).
- **Ảnh hưởng liên module:** `PostsController` tạo bài với `Author = User.Identity.Name` nên bài mới lưu tên công khai thay vì email. TV2 phải đồng bộ `Post.Author`/`PostResponse`, snapshot tên công khai và xử lý bài cũ; TV3 phải cập nhật `scripts/smoke-api.py` (dòng 145 đang kỳ vọng email).
- Test `P14-01..11`; `P13SessionServiceTests` chuyển sang `SessionValidator.ValidateAsync`.

## P1.2 (21/12/2026) · chuẩn hóa và backfill Identity

- `IdentityModule.BackfillAsync` không còn no-op: đọc theo lô 200 dòng (keyset theo `Id`), chỉ cập nhật `Users.SearchText` khi khác, mỗi lô một transaction, chạy lại hội tụ.
- Thêm `Modules/Identity/AccountNormalization.cs` dùng chung cho đăng ký và backfill: `DisplayName` NFC + Trim, `SearchText = SearchKey.From(tên + " " + email)`. Không đổi `NormalizedEmail` (D17), không thêm số điện thoại vào `SearchText`.
- Không đổi schema, API hay status code. Không tạo migration/snapshot.
- Test mới `P12-01..08`; `CliTaskTests.Backfill_is_a_no_op_at_f0` (đã hết hiệu lực) thay bằng ca backfill chạy hai lần trên file DB chung của fixture.

## P1.1 (21/12/2026) · D28 phát triển sớm trên worktree

- **D28**: P1 được triển khai độc lập trên `work/tv1-p1` trước khi F0 toàn nhóm hoàn thành. Không chờ TV2/TV3 cho phần độc lập, **không** merge P1 vào Foundation. `feature/identity` và nghiệm thu tích hợp vẫn chờ SHA F0 trên `develop`.
- Entity mới (`Role`, `ExternalLogin`, `EmailVerification`) đặt trong `Modules/Identity/Models`; cấu hình EF trong `Modules/Identity/Data` để `check_scope.py` nhận đúng TV1. `AppUser`, `AuthSession` giữ nguyên vị trí.
- Không đổi API F0: register vẫn 201 + phiên + ba field `id, email, createdAt`. Login từ chối mật khẩu khi hash null/rỗng bằng 401 chung, không tạo phiên, không rehash.
- `SearchText` ở P1.1 = `SearchKey.From(DisplayName + " " + Email)`; chưa gồm số điện thoại.

## P1-PREP-R1 (21/12/2026) · đính chính theo review

Không đổi runtime. Áp dụng quyết định TL trong tài liệu `docs/identity`:
- **D17** chuẩn hóa: `NormalizedEmail = Trim + ToUpperInvariant` (không dùng SearchKey); `DisplayName` NFC + trim; `SearchText` dùng SearchKey. Không đổi unique key tài khoản cũ trong P1.
- **D18** query contract: `page, pageSize, search, sortBy, sortOrder` cho users/admins/roles, secondary sort theo Id cùng chiều.
- **D19** lỗi xác thực: 401 `invalid_credentials` cho sai mật khẩu/không tồn tại/khóa/đã xóa; 403 `email_unconfirmed` chỉ khi mật khẩu đúng và tài khoản còn dùng được; 403 `admin_required`; 401 `session_invalid`; 403 `forbidden`, kèm precedence.
- **D20** migration: TV3 làm migration chuyển đổi một lần; TV1 backfill chỉ dữ liệu dẫn xuất; không dùng sentinel `SearchText=''` để đổi quyền; không thêm bảng MigrationState.
- **D21** concurrency: `BEGIN IMMEDIATE` qua `SqliteConnection.BeginTransaction(deferred: false)` + `Database.UseTransactionAsync`; bảng lỗi BUSY/LOCKED/409/401/403; interleaving hai Admin.

## P1-PREP-FINAL (21/12/2026) · chốt D22–D27

Không đổi runtime. Chỉ tài liệu `docs/identity` và `docs/contract`:
- **D22** `PUT /api/admin/users/{id}/active` (và `/role`) trả `AdminUserSummary` gồm `id, displayName, email, role, isActive, emailConfirmed, version, updatedAt`; không có `birthYear/address/phoneNumber`. Frontend cập nhật dòng tương ứng, refresh nếu filter/tổng dòng đổi. Endpoint chi tiết vẫn trả hồ sơ đầy đủ.
- **D23** `GET /api/admin/roles` trả `PageResult<RoleSummary>` gồm `id, code, description, isSystem, memberCount`; `memberCount` đếm tài khoản chưa xóa mềm (gồm khóa/chưa xác nhận). Xem thành viên → `/admin/users?role=Admin` dùng lại API users. Không có CRUD role động, không lồng danh sách thành viên.
- **D24** chuyển dữ liệu P1/P2: nếu P1 chạy riêng và có tài khoản phát sinh, TV3 dùng một migration dữ liệu riêng một lần khi chuyển P2 (xử lý tài khoản chưa xác nhận, chưa xóa, thu hồi phiên, không reset quyền/trạng thái); nếu chưa từng chạy riêng, hợp nhất vào migration tích hợp đầu tiên. Không có bảng `MigrationState`, không CLI có nhãn. Trình tự nâng cấp 9 bước (dừng ghi, backup nhất quán, xác minh backup, migration, Identity backfill, Blog backfill, kiểm FK/dữ liệu/session, khởi động, khôi phục backup + code tương thích nếu lỗi).
- **D25** T-A-8 phân loại **provider-level test**: SQLite tạm trong bộ nhớ, bảng fixture riêng, reader đọc dở, `DROP TABLE` trên cùng connection → `SQLITE_LOCKED` mã 6, đóng reader → `DROP TABLE` lại thành công. SQLite 3.55.0 xác nhận `ALTER TABLE ADD COLUMN`/`RENAME COLUMN` với reader mở vẫn thành công, chỉ `DROP TABLE` bị khóa; cần kiểm chứng lại với `Microsoft.Data.Sqlite` khi triển khai. Không phải kiểm thử nghiệp vụ Admin cuối; chưa viết test code.
- **D26** giữ D17; ghi rõ `NormalizedEmail` không chuẩn hóa NFC nên các dạng NFC/NFD có thể tạo hai tài khoản khác nhau. Không đổi thuật toán hay unique key.
- **D27** đính chính số liệu: `git diff --cached --shortstat` là 835 insertions / 15 deletions (không phải +835 "net"); đếm thực tế 59 ID test duy nhất (0 trùng), số "26 ca mới" của báo cáo trước chưa xác minh được. Khi đề cập PR #4 cuối cùng: `git show --shortstat 17ce729` = **+883/−15**, tăng ròng 868 (không gắn số này cho bản staging chưa xác minh).

## P1-PREP (21/12/2026) · sau PR #3

Không đổi hành vi runtime. Bổ sung `docs/identity/` (README, schema, session-rbac, api-contract, migration-handoff, test-plan) và đính chính contract:
- `backend-contract.md`: sửa thứ tự pipeline ở bước 3 (ConfigurePipeline trước HTTPS), tách trạng thái đang chạy với đích khi ghép; bảng CLI nêu backfill Identity rồi Blog khi ghép.
- `integration.md`: tách ba vị trí Add/ConfigurePipeline/Map, cách gọi backfill; bằng chứng gắn rõ với `a1fa33a` chứ không phải `186a9f9`.
- `changes.md`: ghi lại mục này.

## TV1-FIX (21/12/2026) · sau PR #2

Không đổi chữ ký hay API. Sửa tài liệu, test **và manifest route**:
- `routes.jsx`: `/account` dùng `Component: Account` (bỏ guard trùng, TV2 bọc theo `access`).
- `baseline.md`/`integration.md`: tách mốc gốc, mốc hợp đồng `912b2c5` và mốc nghiệm thu F0 chưa xác nhận.
- `backend-contract.md`: nêu `GET /api/health/live`, `GET /api/health/ready` (ready 503 khi chưa sẵn sàng) và thứ tự pipeline.
- `frontend-contract.md`: ghi rõ 401 ngoài `/auth/` mới phát sự kiện; luồng chuyển hướng sau đăng nhập.
- Test: cô lập SQLite bằng `Pooling=False` (bỏ `ClearAllPools`), vòng đời Playwright server dừng/dọn tất định, thêm ca redirect path+query và ca AdminOnly qua `IAuthorizationService` thật.

## P0-R2 (21/12/2026)

- **SearchKey:** chốt thứ tự `NFC → Trim → ToUpperInvariant → NFC` (trước đó: `Trim → ToUpperInvariant → NFC`). Không đổi chữ ký. Lý do: bước NFC đầu gộp dấu tổ hợp trước khi so sánh, bước cuối đảm bảo kết quả dựng sẵn.
- Bổ sung tài liệu `docs/contract/` (README, backend-contract, frontend-contract, integration, changes).

## P0-R1 (21/12/2026)

- Phục hồi baseline sang `f19da53`. Không đổi API contract.
- `apiError` chuyển sang thông báo chung theo ProblemDetails.
- `RequireAuth` thêm tham số `admin` (mặc định `false`), giữ tương thích lời gọi cũ.

## P0 (21/12/2026)

- Tạo các contract dùng chung đầu tiên trong `WebBlog.Api.Shared`.

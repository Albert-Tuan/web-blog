# TEAM INTEGRATION BATCH 01 — Báo cáo tổng hợp

- Worktree: `/run/media/thaus/Lab/1_Project/web-blog-team-integration`
- Branch: `integration/devdiary-v1` (local, **không push / không PR / không merge develop.main**)
- Baseline: `4b757b2ce555a4e3730b9d74a51c6f36892bedda` (`origin/develop` sau PR #17)
- HEAD cuối: `94bedcc8db83ab528f34efd412762b1e26aa6d49`
- Trạng thái: **BLOCKED** (thiếu migration tổng hợp S5 + QA-04 chưa đạt yêu cầu mới). Mọi phần kiểm thử độc lập đều PASS; lý do và bằng chứng ở mục 11.

## 1. Git graph, SHA và parent

```
* 94bedcc fix(integration): reconcile TV1/TV2/TV3 contracts, responsive nav and test fixtures
*   d89ef7a merge(tv2): integrate origin/pr/11 Blog and resolve shared frontend conflicts
|\  
| * 08a637e feat(blog): complete TV2 B1-B6 blog, editor, tags, media and admin features
* |   6ff301c merge(tv3): integrate origin/pr/15 Services into integration/devdiary-v1
|\ \  
| * | 32b7bff test(services): host UI riêng, test SMTP lỗi và ghi chú migration S5
* | | 4b757b2 Merge pull request #17 from Albert-Tuan/fix/qa-02-searchtext
```

| Commit | Parents | SHA đầy đủ |
|---|---|---|
| Baseline | `cc74405`, `0bd09a8` | `4b757b2ce555a4e3730b9d74a51c6f36892bedda` |
| `origin/pr/15` (TV3) | `4b20aa6`, `8979235` | `32b7bffc76eeb0461d452ed4bde696d11e884167` |
| Merge TV3 (Phase A) | `4b757b2`, `32b7bff` | `6ff301c8fdbc78af9cda804eeb5c87eb7fcbd763` |
| `origin/pr/11` (TV2) | `46cb0e3` | `08a637eef76c2eddb47704b22efad916c25a2751` |
| Merge TV2 (Phase B) | `6ff301c`, `08a637e` | `d89ef7a25517df7a4b2596ab5ffcb404200403ac` |
| Fix tương thích (Phase C/E) | `d89ef7a` | `94bedcc8db83ab528f34efd412762b1e26aa6d49` |

Merge-base: `HEAD` ↔ `origin/pr/15` = `0bd09a87ea31a22b3ce61a6c8200b94d9ed8224c`; `HEAD` ↔ `origin/pr/11` = `46cb0e36339fefd5886c7febc81c3981a71003d5`.

`git merge-tree --write-tree HEAD origin/pr/11` sau Phase A báo 5 conflict (thêm `WebBlog.Api.csproj` so với 4 conflict baseline).

## 2. Conflict và cách resolve

| File | Resolve |
|---|---|
| `backend/WebBlog.Api/WebBlog.Api.csproj` | Giữ **cả** `MailKit 5.2.1` (TV3) và `HtmlSanitizer 11.0.112` (TV2); không đổi version khác. |
| `package.json` | Giữ Axios `^1.23.0` của develop + thêm `@tinymce/tinymce-react ^6.3.1` (TV2); không downgrade về `^1.21.0`. |
| `package-lock.json` | Giữ `axios 1.23.0`, `@tinymce/tinymce-react 6.3.1` và các entry `prismjs`, `prop-types`, `proxy-from-env` từ TV2; `npm ci` + `npm audit` sạch. |
| `src/components/Header.jsx` | Giữ nguyên TV1 (`useId`, `menu-toggle` <=900px, Guest/User/Admin, logout/account, `aria-expanded`, Escape, click-outside/closeOnLink, `.mobile-account-actions`) + danh sách menu lấy từ `routesFor()` của cả 3 manifest; không trùng nút. Bỏ prefix `⛭` trên admin item để menu 22 mục nằm gọn 1 hàng. |
| `src/shared/ListToolbar.jsx` | Hợp nhất: debounce **duy nhất 300ms**, URL query sync, `filters` hỗ trợ cả `options` lẫn `type: 'date'|'number'|'text'` + `min/placeholder`, `sortValue` đọc `sort` hoặc `sortBy|sortOrder`, mobile toggle `#dd-toolbar-filters`, `reset`. Phù hợp Admin TV1, Blog TV2, Services TV3. |

Auto-merge được kiểm tra (đặc biệt `Program.cs`, `ServicesPipeline`, `IdentityModule`, `ServicesModule`, `BlogModule`, `App.jsx`, `routes.js`, `BlogUI.css`, `.env.example`).

## 3. Chức năng thực tế đã triển khai

- **TV1 (Identity, baseline + PR #17)**: đăng ký/đăng nhập/đăng xuất, phiên cookie + DB `AuthSessions`, reauth, xác minh email + outbox/SMTP, Google OAuth + liên kết tài khoản, quản trị người dùng/vai trò, `BootstrapAdmin` CLI, 21 CHECK Identity, backfill `SearchText`.
- **TV2 (Blog, PR #11)**: `Categories`/`Tags`/`PostTags`/`Comments`/media; `Posts` với `Status Draft/Published/Hidden`, `Version`, `AuthorId` + author snapshot, `IsPremium`, `ThumbnailUrl`, `Search*`; `RichTextEditor` (TinyMCE + fallback HTML), upload ảnh, B1–B9 query/lọc/sắp xếp, Premium gating qua `IPremiumReader`, permission tác giả/Admin, backfill `__LegacyPostTags`.
- **TV3 (Services, PR #15)**: `Contacts` + Admin xử lý; `PremiumPlans`/`Payments`/`Subscriptions`, reader Premium thật (`PremiumReader`), VNPay gateway + IPN/return, Dashboard `IIdentityStats` + `IBlogStats`, `SmtpMailSender` (MailKit, chỉ đăng ký khi có `Mail:Host`), rate limit `contacts`/`payments`, `/api/health/live`, `/api/health/ready` (`ServicesReadiness`), Docker/Caddy/compose.

`Program.cs` gọi đúng một lần `IdentityModule.Add/Map`, `BlogModule.Add/Map`, `ServicesModule.Add/Map` và `app.UseContractPipeline()` (middleware order: exception → status pages → forwarded headers → HTTPS → CORS → **Session** → Auth → Authorization → RateLimiter → MapControllers). `--task backfill` gọi lần lượt Identity → Blog → Services.

## 4. Placeholder, TODO, chưa kết nối

| Hạng mục | Owner | Bằng chứng |
|---|---|---|
| Migration S5 (`DevDiaryV12`) chưa có | TV3 | Chỉ có 3 migration cũ; `has-pending-model-changes` báo pending; `docs/release/migration-s5.md` ghi rõ chờ ghép chính thức. |
| `VITE_TINYMCE_API_KEY` chưa cấu hình → dùng textarea HTML dự phòng | TV2/TV3 | `RichTextEditor.jsx` thông báo rõ; không phải lỗi. |
| `Mail:Host` / Google OAuth / VNPAY credentials | TV3/TV1 | Chỉ có tên khóa trong `.env.example`, `deploy/*.env.example`; `UnconfiguredMailSender` / `google_unconfigured` trả 503 rõ ràng. |
| `bootstrap-admin` yêu cầu cấu hình riêng | TV1 | Có sẵn CLI, chạy bằng `BootstrapAdmin__*`; không dùng credential thật. |
| `docs/contract/integration.md` | TV1 | Còn mô tả trạng thái F0 (cũ); không cập nhật trong phạm vi batch. |
| QA-04 `BlogBackfill` | TV2 | Xem mục 7/8. |

Không có `NotImplementedException` hay stub business logic trong production; `ServicesModule.BackfillAsync` là no-op có chủ đích (Services không có cột dẫn xuất).

## 5. Lỗi tương thích đã sửa (commit `94bedcc`)

| # | Lỗi | Cách sửa |
|---|---|---|
| C-01 | 3 test Identity không build: `Post.Tags` bị TV2 xóa (`P11AccountStateTests`, `P12PreservationTests`, `P15TransactionTests`) | Cập nhật fixture sang `Status="Published"`; `P12_06` snapshot cột `Status` thay `Tags`; giữ nguyên mục tiêu assertion FK/SetNull/preservation. |
| C-02 | 5 test Blog fail (cookie hết hạn, `PostResponse.status` số thay chuỗi) do `BlogHost.DefaultUtc = 2026-12-30` cũ hơn mốc Premium `2027-01-20` | Đổi `DefaultUtc = 2027-02-01` (sau mọi mốc fixture); 13/13 PASS. |
| C-03 | `P14_07` trả 404 do `content="c"` bị bộ lọc HTML TV2 loại và mặc định `Draft` | Fixture dùng `<p>nội dung bài P14</p>` + `status="Published"`; giữ nguyên assertion `Author`/`AuthorId` công khai. |
| C-04 | `Header` + 22 mục menu gây tràn ngang 301px @1024, 93px @1440, 86px @375 | `nav-list` cho phép wrap desktop, thu gọn font/padding ở >=1024px, bỏ prefix `⛭`, mở `.dd-layout .container` desktop tới 1280px: **UI-01 1 hàng @1440 vẫn đạt**, không overflow mọi viewport. |
| C-05 | `scripts/smoke-browser.mjs` (TV3) lỗi thời với hợp đồng TV2 | Cập nhật selector/luồng: `Tiêu đề`/`Tóm tắt`/`Thẻ`/`textarea#content`, lưu Draft → đổi Published, assertion ownership cho phép `Not Found`, xóa bài qua `ConfirmDialog`. Không hạ assertion bảo mật/CRUD. |

Không đổi production API chỉ để chiều theo test lỗi thời; các thay đổi production duy nhất là `Header.jsx` và `index.css` để tương thích responsive đa module.

## 6. Regression trước và sau integration

| Kiểm tra | Baseline develop | Sau integration (HEAD `94bedcc`) |
|---|---|---|
| `dotnet build backend/WebBlog.Api -c Release` | PASS | **PASS** (0 warning, 0 error) |
| `dotnet test tests/identity/Module.Tests.csproj` | 245 | **244 PASS / 1 FAIL** (`CliTaskTests.Migrate_creates_the_schema_then_exits`, nguyên nhân S5 — mục 7) |
| `dotnet test tests/blog/Module.Tests.csproj` | 7 | **13 PASS / 0 FAIL** |
| `dotnet test tests/services/Services.Tests.csproj` | 10 | **70 PASS / 0 FAIL** |
| Tổng .NET | 262 | **327 PASS / 1 FAIL** (328 tổng) |
| `dotnet ef migrations has-pending-model-changes` | sạch | **PENDING** (S5) |
| `npm ci` / `npm audit` | 0 vulnerabilities | **PASS, 0 vulnerabilities** (68 packages) |
| `npm run lint` / `npm run build` | PASS | **PASS** |
| Playwright Identity (`tests/identity/ui`) | 61 | **61 PASS / 0 FAIL** |
| Playwright Blog (`tests/blog/ui`) | – | **3 PASS / 0 FAIL** |
| Playwright Services (`tests/services/ui`) | – | **5 PASS / 0 FAIL** |
| `npm run test:browser` | (TV3) | **PASS** (sau C-05) |
| `python3 scripts/smoke-api.py` | 215 HTTP checks PASS | **BLOCKED** ở `has-pending-model-changes` và `--task migrate` (`PendingModelChangesWarning`) trước khi tới 215 HTTP checks |

Test bị mất/đổi tên/skip: **không có** (0 skipped ở cả 3 project). Tăng số ca do TV2/TV3 bổ sung test. TRX lưu ngoài repo: `/tmp/final-identity.trx`, `/tmp/final-blog.trx`, `/tmp/final-services.trx`, `/tmp/int-pw-*.log`, `/tmp/int-browser5.log`.

## 7. Migration còn thiếu và bàn giao TV3

Xem chi tiết **[docs/qa/team-migration-handoff.md](team-migration-handoff.md)** (kèm `docs/release/migration-s5.md`, `docs/blog/schema.md`, `docs/services/schema.md`).

- Model hiện tại: **14 bảng**, **57 CHECK** (snapshot cũ: 21 CHECK), seed `Roles=2`, `Categories=1`, `Posts=8`, `Tags=21`, `PostTags=24`, `PremiumPlans=1`.
- Ba migration lịch sử vẫn nguyên vẹn; **không tự tạo/sửa migration**, **không suppress `PendingModelChangesWarning`**.
- `--task ensure-created` (chỉ Testing) tạo đúng 14 bảng / 57 CHECK / `foreign_key_check` sạch → **không** được tính là migration PASS.
- `--task migrate` thất bại với `PendingModelChangesWarning` → 1 test Identity fail + `smoke-api.py` dừng sớm.
- S5 phải chụp `Posts.Tags` → `__LegacyPostTags`, drop/ thêm cột đúng thứ tự, `Status` default `"Published"`, `UpdatedAt = PublishedAt` trước CHECK/index, giữ dữ liệu bài mẫu đã sửa, rồi chạy `backfill` 2 lần idempotent trên bản copy DB legacy.

Kiểm tra QA:
- **QA-01** (`EmailConfirmed` legacy = 0): do `IdentityBackfill` xử lý; chờ S5 để chạy lại `smoke-api.py`.
- **QA-02** (`SearchText` rỗng trước backfill): đã sửa trong migration P5 của PR #17; DB cũ chạy P5 trước đó chỉ cần `--task backfill`.
- **QA-04** (email tác giả legacy): **chưa đạt yêu cầu mới** — `BlogBackfill.BackfillPostsAsync` thay bằng `Thành viên {AuthorId}`/`Ban biên tập` thay vì ưu tiên `Users.DisplayName`; cần TV2 chỉnh (xem mục 8).

## 8. Lỗi còn lại phân theo owner

| Owner | Lỗi / công việc | Mức |
|---|---|---|
| **TV3** | Sinh và kiểm chứng migration S5 `DevDiaryV12` theo handoff; sau đó `smoke-api.py` và `CliTaskTests.Migrate_creates_the_schema_then_exits` mới PASS. | **Blocker** |
| **TV2** | QA-04: `BlogBackfill.BackfillPostsAsync` ưu tiên `Users.DisplayName` công khai trước khi fallback; cập nhật `XB06_Backfill...` tương ứng. | Cao |
| **TV1** | Cập nhật `docs/contract/integration.md` còn mô tả F0; rà soát lại assertion `smoke-api.py` (`schema()` đang hardcode 21 CHECK / 7 bảng) khi S5 xong. | Trung bình |
| **TV3** | Cấu hình production SMTP, VNPAY, Google OAuth, DataProtection keys root (hiện cố ý để trống). | Triển khai |

## 9. Chức năng chưa đủ điều kiện nghiệm thu

1. Upgrade DB legacy / chạy `--task migrate` / `scripts/smoke-api.py` / `CliTaskTests.Migrate_creates_the_schema_then_exits` — chờ S5.
2. Nghiệm thu QA-04 trên DB legacy có `Posts.Author` là email — chờ TV2 sửa backfill.
3. Triển khai thật Google OAuth, SMTP, VNPAY (chưa có credential thật theo giới hạn).

## 10. File production đã thay đổi khi integration

Chỉ 2 file production ngoài các file được ghép nguyên vẹn từ PR #11/#15:
- `src/components/Header.jsx` — resolve conflict + bỏ prefix `⛭` để menu hợp nhất 1 hàng.
- `src/index.css` — cho phép nav wrap trên desktop hẹp, thu gọn font/padding >=1024px, mở `.dd-layout .container` desktop tới 1280px; **không** sửa CHECK/contract/API.

Các file test/script/fixture đã cập nhật: `tests/identity/P11AccountStateTests.cs`, `P12PreservationTests.cs`, `P14PrincipalApiTests.cs`, `P15TransactionTests.cs`, `tests/blog/BlogHost.cs`, `scripts/smoke-browser.mjs`.
Tài liệu mới: `docs/qa/team-migration-handoff.md`, `docs/qa/team-integration-batch01.md`.

## 11. Trạng thái READY / BLOCKED + bằng chứng

**BLOCKED** — không phải do lỗi tích hợp source, mà do thiếu migration tổng hợp S5 thuộc TV3:

- Bằng chứng chặn: `dotnet ef migrations has-pending-model-changes` → `Changes have been made to the model since the last migration`; `--task migrate` → `PendingModelChangesWarning`; `CliTaskTests.Migrate_creates_the_schema_then_exits` 1/245 fail; `smoke-api.py` dừng ở bước ef check.
- Bằng chứng các phần còn lại sẵn sàng: build Release 0 warning/0 error; 327 .NET test PASS (trong đó 70/70 Services, 13/13 Blog, 244/245 Identity); 61 Playwright Identity + 3 Blog + 5 Services PASS; `npm ci`/`lint`/`build`/`audit`/`test:browser` PASS; `--task ensure-created` + `--task backfill` trên SQLite tạm exit 0, 14 bảng / 57 CHECK / FK sạch.

## 12. Git status, diff --check, HEAD cuối

```
## integration/devdiary-v1
nothing to commit, working tree clean
$ git diff --check   # sạch
$ git rev-parse HEAD
94bedcc8db83ab528f34efd412762b1e26aa6d49
```

Không commit artifact, log, SQLite, `node_modules`, `dist`, `test-results` hay credential (đều nằm ngoài tracking / đã ignore). Screenshot `docs/blog/screenshots/*.png` bị TV2 Playwright ghi đè trong lúc chạy đã được khôi phục về nội dung gốc.

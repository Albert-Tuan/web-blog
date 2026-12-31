# DevDiary · Batch 04A · BLOCKED

Branch `test/tv1-integration-audit`, baseline `1a558c8bf11a49cacfb3cb22d4fbae46230b8771`, mã kiểm thử `82992ed`. Commit chứa báo cáo chỉ bổ sung tài liệu. Không đổi production, migration hay test đang có của Cursor.

**Quyết định cần thiết** — xử lý QA-01 trước khi nâng cấp dữ liệu thật. Không tìm thấy Spec v1.2 độc lập trong workspace. Căn cứ nghiệp vụ là docs/identity/{api-contract,schema,migration-handoff,session-rbac}.md và docs/contract/changes.md. Các mô tả F0 về 201 và bootstrap chưa có trong tài liệu nền đã cũ so với P2 và P3. Baseline đã có e5d01a7 và kiểm tra 202. Không quy các yêu cầu này trực tiếp cho Spec.

## Phương pháp và kết quả

Chạy từ git archive của baseline trong /tmp, sau đó thêm đúng bốn script ở commit kiểm thử. Fedora 44, SDK 10.0.116, EF CLI 10.0.14, Node 24.22.1, npm 11.19.1, Python 3.14.11. SQLite file riêng, Testing, outbox tạm, cổng loopback động. Log và TRX của lượt này ở `/tmp/tmp.YviaIO3UyJ` (tạm thời). Các số .NET theo thứ tự tổng / qua / lỗi / bỏ qua, kèm exit code.

| Kiểm tra | Baseline | Cuối |
|---|---|---|
| dotnet build backend/WebBlog.Api | 0 | 0 |
| Identity | 212 / 211 / 1 / 0 · exit 1 | 212 / 212 / 0 / 0 · exit 0 |
| Blog | 7 / 7 / 0 / 0 · exit 0 | 7 / 7 / 0 / 0 · exit 0 |
| Services | 10 / 10 / 0 / 0 · exit 0 | 10 / 10 / 0 / 0 · exit 0 |
| EF has-pending-model-changes | 0, không pending | 0, không pending |
| npm ci, lint, build | 0 / 0 / 0 | 0 / 0 / 0 |
| API Kestrel + migration thật | 103 HTTP · exit 0 | 2 lần × 170 HTTP hoàn tất · mỗi lần exit 1 do MIG-03 |
| npm run test:browser | PASS · 0 | PASS · 0 |

Browser smoke cũ dùng EnsureCreated. INT-05 dùng Chromium + Vite trên chính Kestrel sau upgrade. Các test .NET gồm fixture và dịch vụ, tách khỏi số HTTP. Baseline `GoogleSetupAtomicityTests.cs:270–277` nhận 204 và 401, dòng 271 chỉ cho 204…400. Lượt cuối qua mà không đổi code test hoặc production. TV1 cần đối chiếu thời điểm phiên bị thu hồi với kỳ vọng request thứ hai. Chưa đủ bằng chứng kết luận lỗi production hay nới assertion.

## Tái hiện

Tại root sau npm ci và cài Chromium cho Playwright, chạy hai lần độc lập.

```sh
AUDIT_UI=1 python3 -B scripts/smoke-api.py
AUDIT_UI=1 python3 -B scripts/smoke-api.py
```

Chạy không đặt AUDIT_UI để chỉ kiểm tra API và migration. Script tạo DB fresh và DB F0 tại 20261103063046_AddUsersSessionsAndPostOwnership, thêm 2 user ID không liên tục, 2 phiên còn hạn, một bài có chủ cùng 8 seed không chủ. CLI migrate lên P5, kiểm tra trước backfill, chạy backfill → migrate → backfill và so toàn bộ bản ghi. Sai lệch MIG-03 được báo sau các kiểm tra HTTP để vẫn thấy kết quả độc lập.

## Ma trận migration · VERIFIED BY RUNTIME

| ID | Kết quả cả hai lượt |
|---|---|
| MIG-01 | PASS · fresh, 6 bảng nghiệp vụ, 5 FK, 12 index theo cột và unique, 21 biểu thức CHECK đối chiếu snapshot, hash nullable, seed |
| MIG-02 | PASS · nâng cấp F0, 2 user, 9 bài, 2 phiên cũ còn 0 |
| MIG-03 | **FAIL** · QA-01 và QA-02. Giữ ID, email, normalized email, hash, CreatedAt, toàn bộ bài và AuthorId. Tên, UpdatedAt, Version, RoleId, IsActive, DeletedAt đúng |
| MIG-04 | PASS · SearchText đúng sau backfill, phiên cũ không hồi sinh |
| MIG-05 | PASS · integrity_check ok, foreign_key_check rỗng, 2 role, 8 seed, 3 migration và CHECK khớp |
| MIG-06 | PASS · migrate và backfill lại giữ nguyên dữ liệu và history |
| MIG-07 | PASS · live, ready, đọc bài legacy, ghi và đọc bài mới, restart |

EF cảnh báo 30200 khi có SQL trong lúc chờ rebuild Users và 20410 về PRAGMA ngoài transaction. Không thấy hỏng DB khi chạy hoàn tất. **UNVERIFIED** — phục hồi nếu mất điện giữa migration, đăng nhập trực tiếp bằng hash F0 (fixture chỉ kiểm tra bảo toàn giá trị), và thử từng giá trị vi phạm CHECK trên DB migrate. So sánh DDL không thay thế các ca ghi sai.

## Ma trận nghiệp vụ

| ID | Bằng chứng |
|---|---|
| INT-01 | VERIFIED BY RUNTIME · đăng ký, xác minh, login, CRUD, danh sách, chi tiết, ownership, logout |
| INT-02 | VERIFIED BY RUNTIME · bài mới mang tên Alice Mới và đúng ID |
| INT-03 | CONTRACT DECISION REQUIRED · list và detail bài cũ cùng giữ Alice Đẹp. VERIFIED BY SOURCE tại PostsController.cs:33,40–49. TL/TV2 chốt snapshot hay tên hiện hành |
| INT-04 | VERIFIED BY RUNTIME · khóa thu hồi phiên, login 401 invalid_credentials, mở khóa login lại thành công |
| INT-05 | VERIFIED BY RUNTIME · User → Admin, phiên cũ bị thu hồi, DTO login và me đúng, UI mở trang Quản lý người dùng |
| INT-06 | VERIFIED BY RUNTIME · User/Admin lần lượt 5/1 khi khóa, 4/2 sau nâng quyền, 4/1 sau xóa mềm. Tính cả tài khoản chờ |
| INT-07 | VERIFIED BY RUNTIME · health Kestrel. Test dịch vụ riêng P14StatsAndRehashTests và BlogModuleTests qua. VERIFIED BY SOURCE · IdentityStats.cs đếm active, confirmed, chưa xóa. BlogStats.cs đếm mọi bài B0. Không kiểm dashboard HTTP |
| INT-08 | VERIFIED BY RUNTIME · UserResponse, AdminUserSummary, nullable profile, UTC Z, status và code xác minh, đăng nhập, phiên |

Smoke giữ kiểm tra 202, thời gian resend, không cấp phiên, CRUD và quyền sở hữu. Bổ sung xác minh lần hai 400 verification_invalid, profile và Version qua đăng nhập lại, đổi mật khẩu và đăng xuất, bootstrap kèm xác minh, Admin detail/update, phân trang, sort, filter, search, role và health. Chọn seed theo AuthorId null. Không in thân lỗi HTTP hay log máy chủ khi assertion thất bại.

## Sai lệch implementation

Cả hai phát hiện thuộc TV3 tại `backend/WebBlog.Api/Migrations/20261228123905_P5GooglePasswordlessAndExternalLogins.cs`. Tái hiện bằng lệnh trên, kiểm tra ngay sau migrate F0 trước backfill. Bằng chứng runtime ở audit1.log và audit2.log, mã kiểm tra tại scripts/integration/migration.py:75–79.

**QA-01 · Cao · BLOCKED** — Dòng 62–63 đặt EmailConfirmed=1 cho cả 17 và 308. Handoff dòng 11 và schema dòng 240 yêu cầu 0. Tài khoản cũ được coi là đã xác minh dù fixture chưa xác minh. Backfill không sửa trạng thái này. TV3 và TV1 cần chốt chính sách với TL, sửa bước chuyển đổi cho DB chưa nâng cấp và xác định đúng nhóm bị ảnh hưởng trên DB đã chạy. Không reset hàng loạt tài khoản đã xác minh hợp lệ.

**QA-02 · Thấp** — Dòng 97–99 ghép tên và email trước backfill. Handoff dòng 11 yêu cầu chuỗi rỗng tạm thời. Cả hai dòng đều khác rỗng. Sau backfill dữ liệu đúng SearchKey. TV3 nên để rỗng theo handoff hoặc xin TL duyệt thay đổi hợp đồng trung gian. Giữ bước backfill trước startup.

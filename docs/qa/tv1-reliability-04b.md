# DevDiary · Batch 04B · BLOCKED

Worktree web-blog-codex-integration, nhánh `test/tv1-integration-audit`, baseline `1c866fc498a1a0e11fe844c272d2840b0b5bea26`. Giữ nguyên 82992ed và 1c866fc. Mã kiểm thử 04B ở 8087f37 và 878e46f.

**Chặn nâng cấp thực tế.** QA-01 cho phép tài khoản F0 chưa có bằng chứng xác minh đăng nhập ngay. QA-02 vẫn lệch hợp đồng trung gian. QA-04 cần quyết định xử lý dữ liệu lịch sử trước khi đưa bài cũ ra công khai.

Đối chiếu read-only local `fix/tv1-audit-r1` tại 1a558c8bf11a49cacfb3cb22d4fbae46230b8771. Diff từ cùng SHA rỗng, worktree Cursor sạch. Không có bằng chứng nhánh này đã sửa QA-01, QA-02 hoặc concurrency. Không suy rộng sang remote chưa fetch hay nhánh khác.

## Phương pháp và kết quả

Chạy trên git archive baseline trong /tmp rồi đưa các file kiểm thử vào bản sao, kiểm tra cùng mã đã commit. SQLite tạm, Testing outbox, OAuth giả trên loopback. Không dùng dịch vụ ngoài cho luồng nghiệp vụ. Số .NET đọc từ TRX Counters. Nhật ký, TRX và script điều phối tạm ở `/tmp/tmp.NN3wtKaXrS`. Không cộng các lượt lặp vào regression cuối.

| Phạm vi | Tổng | Qua | Lỗi | Không chạy | Exit |
|---|---:|---:|---:|---:|---|
| Identity baseline | 212 | 212 | 0 | 0 | 0 |
| Identity cuối | 214 | 214 | 0 | 0 | 0 |
| Blog | 7 | 7 | 0 | 0 | 0 |
| Services | 10 | 10 | 0 | 0 | 0 |
| Hai test IntegrationAudit × 3 | 6 | 6 | 0 | 0 | 0 |
| P4 riêng | 13 | 13 | 0 | 0 | 0 |

npm ci, lint, build backend và EF pending model check qua. Hai lượt cuối `AUDIT_UI=1 python3 -B scripts/smoke-api.py` sau npm ci và cài Chromium hoàn tất 202 HTTP mỗi lượt, exit 1 vì QA-01, QA-02 và hậu quả của QA-01 tại REL-02. Kestrel thật, Playwright và kiểm tra DB tách khỏi TRX. Không chạy lại toàn bộ frontend build/browser smoke 04A trong batch này.

## REL-01 · QA-03 · TV1 · Trung bình

`tests/identity/GoogleSetupAtomicityTests.cs:238–277`, `Module.Tests.GoogleSetupAtomicityTests.Concurrent_setup_with_same_proof_commits_at_most_once`. Chạy dotnet test tests/identity/Module.Tests.csproj với --filter FullyQualifiedName~Concurrent_setup_with_same_proof_commits_at_most_once, --no-build sau build và TRX riêng từng lượt.

| Môi trường | Test đích | Nhóm |
|---|---|---|
| Riêng 20 tiến trình | 18/20 (90%) | solo10, solo14 exit 1, còn lại 0 |
| P5GoogleAuthTests và GoogleSetupAtomicityTests × 3 | 3/3 | 42/42 |
| Toàn Identity trước và sau | 2/2 | 212/212 và 214/214 |

**VERIFIED BY RUNTIME** — hai lỗi đều tại dòng 271, có 204 và 401. Test kiểm khoảng 204–400, có thể nhận cả mã không dự kiến, và dừng trước khi đọc DB khi có 401. Không có bằng chứng hai lần commit. Lỗi xuất hiện cả khi chạy riêng.

**VERIFIED BY SOURCE** — mỗi ca tạo Host riêng, P11Host.cs:45–76,112–116 dùng file GUID, EnsureCreated, WebApplicationFactory và dispose. Provider loopback riêng, CookieContainer của Host riêng. Hai client trong ca cùng trạng thái đăng nhập có chủ đích. Fixture tạo local login rồi xóa hash (172–203). Task.WhenAll dòng 269 đợi cả hai, không đảm bảo cả hai đã qua xác thực trước commit. Dùng thời gian thực, hạn setup 5 phút, không thấy bằng chứng hết hạn hay xung đột cổng. GoogleAccountService.cs:176–207 thu hồi mọi phiên cùng transaction. GoogleAuthController.cs:250–270 có Authorize. Nếu xác thực diễn ra sau khi phiên bị thu hồi, 401 phù hợp với session-rbac và api-contract.md:64. Chưa có trace thứ tự hai request thất bại để kết luận nguyên nhân duy nhất.

**Phân loại** — đã chứng minh test không ổn định, nghiêng về đồng bộ và kỳ vọng test. Chưa kết luận production sai. TV1 nên đồng bộ ở điểm vào nghiệp vụ, kiểm DB trước khi phân loại HTTP và chốt mã theo từng thứ tự. Không sửa test cũ, không thêm retry. Regression độc lập IntegrationAuditReliability.cs dùng hai phiên hợp lệ tạo qua service, hai DI scope, cùng chờ một tín hiệu. Kiểm đúng một lần thành công, một AccountUnavailable, Version 1→2, hash có và 2→0 phiên. Đây là kiểm tra service với danh tính giả, chưa tái hiện tất định HTTP 401 với cùng proof.

## REL-02 · Legacy end-to-end

Dùng PasswordHasher của ASP.NET Core qua LegacyHash.cs, mật khẩu tổng hợp qua stdin và hash trong thư mục tạm. F0 có hai tài khoản, bài có chủ và 8 seed. Chạy migration EF, backfill, migrate, backfill. ID, email, normalized email, hash, ngày tạo và bài viết được so sánh nội bộ.

| Bước | Upgrade thật | Bản sao đối chứng |
|---|---|---|
| 1–4 | PASS, bảo toàn dữ liệu | Sao chép bằng SQLite backup sau bước 6 |
| 5 | FAIL, cả 17 và 308 có EmailConfirmed=1 | Chỉ đặt lại user 17 về false và xóa phiên của user đó trên bản sao |
| 6 | FAIL, đúng mật khẩu trả 200 thay vì 403 email_unconfirmed | PASS, 403 đúng code |
| 7–10 | BLOCKED | PASS, resend 202, Testing outbox, verify 204, login 200 mật khẩu gốc |
| 11–12 | BLOCKED trong chuỗi xác minh | PASS, hồ sơ và bài cũ còn nguyên, tạo bài 201 đúng tác giả |

TV3 xử lý `20261228123905_P5GooglePasswordlessAndExternalLogins.cs:62–63,97–99`. TL yêu cầu false và SearchText rỗng trước backfill. Thực tế chuỗi ghép tên và email đã tồn tại. Sau backfill khóa tìm kiếm khớp cho cả hai fixture. Không sửa DB upgrade để ép workflow qua.

## REL-03 · 21 CHECK · VERIFIED BY RUNTIME

Mỗi DB có 21 phép ghi hợp lệ và 31 phép ghi không hợp lệ mỗi lượt. Mỗi hàng dùng savepoint riêng rồi rollback. OK là ghi thành công một dòng. 275 là SQLITE_CONSTRAINT_CHECK kèm đúng tên. NOT NULL, FK và UNIQUE không được tính là CHECK. T là ngày tạo 2026-01-02 00:00:00, hạn mặc định T+1 ngày. Đối chiếu schema.md:159 và P16SchemaTests.cs. Cả hai lượt cho cùng kết quả.

| Tên | Hợp lệ | Bị từ chối | Fresh | F0 upgrade |
|---|---|---|---|---|
| `CK_Roles_Code_Length` | 20 ký tự | 21 ký tự, 0 ký tự | OK / 275 | OK / 275 |
| `CK_Roles_Description_Length` | 200 ký tự | 201 ký tự | OK / 275 | OK / 275 |
| `CK_Users_Email_Length` | 254 ký tự | 255 ký tự, 0 ký tự | OK / 275 | OK / 275 |
| `CK_Users_NormalizedEmail_Length` | 254 ký tự | 255 ký tự, 0 ký tự | OK / 275 | OK / 275 |
| `CK_Users_DisplayName_Length` | 80 ký tự | 81 ký tự, 1 ký tự | OK / 275 | OK / 275 |
| `CK_Users_Address_Length` | 255 ký tự | 256 ký tự | OK / 275 | OK / 275 |
| `CK_Users_PhoneNumber_Length` | 20 ký tự | 21 ký tự | OK / 275 | OK / 275 |
| `CK_AuthSessions_Id_Length` | 32 ký tự | 33 ký tự, 0 ký tự | OK / 275 | OK / 275 |
| `CK_ExternalLogins_Provider_Length` | 50 ký tự | 51 ký tự, 0 ký tự | OK / 275 | OK / 275 |
| `CK_ExternalLogins_Subject_Length` | 255 ký tự | 256 ký tự, 0 ký tự | OK / 275 | OK / 275 |
| `CK_EmailVerifications_TokenHash_Length` | 64 ký tự | 65 ký tự, 0 ký tự | OK / 275 | OK / 275 |
| `CK_Users_EmailConfirmed_Bool` | 1 | 2 | OK / 275 | OK / 275 |
| `CK_Users_IsActive_Bool` | 1 | 2 | OK / 275 | OK / 275 |
| `CK_Roles_IsSystem_Bool` | 1 | 2 | OK / 275 | OK / 275 |
| `CK_Users_BirthYear_Range` | 1900 | 1899 | OK / 275 | OK / 275 |
| `CK_Users_Version_Positive` | 1 | 0, 1.5 | OK / 275 | OK / 275 |
| `CK_Users_UpdatedAt_After_CreatedAt` | T | T−1d | OK / 275 | OK / 275 |
| `CK_EmailVerifications_ExpiresAt_After_CreatedAt` | T+1d | T | OK / 275 | OK / 275 |
| `CK_EmailVerifications_UsedAt_Range` | T | T−1d, T+1d | OK / 275 | OK / 275 |
| `CK_EmailVerifications_RevokedAt_Range` | T | T−1d | OK / 275 | OK / 275 |
| `CK_EmailVerifications_UsedAt_RevokedAt_MutuallyExclusive` | NULL (RevokedAt=T) | T (RevokedAt=T) | OK / 275 | OK / 275 |

## REL-04 · Snapshot và QA-04

**PASS INT-03 theo quyết định TL.** Alice Đẹp tạo P1, đổi thành Alice Mới rồi tạo P2. Cả danh sách và chi tiết giữ tên A cho P1, B cho P2, cùng AuthorId, khác email. Bob sửa cả hai đều bị từ chối 403. PostsController.cs:33,45,56 lưu tên khi tạo và dùng ID khi kiểm quyền.

**QA-04 · Cao · TV2 và TV3.** F0 lưu email tổng hợp tại Post.Author. Sau nâng cấp, khách đọc được giá trị đó qua API, thẻ trên /blog và trang chi tiết trong cả hai lượt Chromium. Bằng chứng verified1.log và verified2.log, dòng REL-04. PostResponse.cs:9 trả trực tiếp post.Author, PostCard.jsx:12 và PostDetail.jsx:59 hiển thị nguyên giá trị. TL chưa quy định phương án cho email lịch sử. Đề xuất TL duyệt tên thay thế trung tính cho bản ghi lịch sử chứa email và kế hoạch đối soát dữ liệu trước khi công khai. Không đổi ownership hay cập nhật động mọi snapshot. Không kết luận về số bài thật bị ảnh hưởng.

## REL-05 · Review chất lượng test Identity

Đường dẫn dưới tests/identity. Owner TV1 trừ khi nêu riêng.

| ID | Nguồn và rủi ro | Khuyến nghị hoặc regression |
|---|---|---|
| QA-05 | P16SchemaTests.cs:413–423 tên nói về snapshot hiện hành nhưng chỉ đọc migration F0 năm 2026 và đếm CHECK bằng EnsureCreated. Vẫn xanh khi snapshot mới đã có Identity | Đổi tên thành kiểm tra lịch sử F0. REL-03 kiểm schema thực tế, độc lập với test cũ |
| QA-06 | P2EmailVerificationTests.cs:191–210 khóa rồi xóa cùng user, còn IsActive=false. Chỉ kiểm điều kiện khóa cũng có thể qua cả hai nhánh | IntegrationAuditReliability.cs kiểm user active đã xóa mềm ngoài cooldown, tình trạng xác minh, thư và DB |
| QA-07 | P3AccountApiTests.cs:236–288 tên CLI nhưng tự dựng DI và gọi BootstrapAdmin.RunAsync. Không phát hiện hỏng wiring CLI | Ghi rõ phạm vi service. Smoke gọi DLL --task bootstrap-admin thật, xác minh và admin-login |
| QA-08 | P4AdminApiTests.cs:22–30,98,128,152,168,271,300,332 trả host nhưng 7 nơi không dispose. Chạy riêng P4 với TMPDIR trống, 13/13 qua nhưng còn 7 p11-api-*.db | Dùng await using tại 7 nơi, dispose khi khởi tạo thất bại. P11Host.cs:112–116 mới thực hiện xóa DB |
| QA-09 | P4AdminApiTests.cs:332–357 user 2 chưa đăng nhập nên kiểm phiên rỗng có thể qua dù không revoke. P11Host.cs:31–34 chỉ lưu email người nhận, không thể kiểm nội dung thư qua địa chỉ | Smoke 04B xác nhận phiên sống trước reset, 401 sau reset, login mật khẩu mới, version tăng và đúng một thông báo Testing. Nội dung SMTP thật chưa kiểm |
| QA-10 | GoogleSetupAtomicityTests.cs:206–234 test rollback UpdatedAt chỉ gán biến sau lỗi, không có giá trị trước và assertion | Chụp trước fault, đọc DB mới sau rollback và so sánh |
| QA-11 | P5GoogleAuthTests.cs:324–347 ba lần đăng nhập cùng mật khẩu, biến emailOnlyLogin vẫn gửi password. Hai lần mở liên kết chỉ kiểm 200 | Tách precondition và kiểm kết quả nghiệp vụ. Không tính đây là bằng chứng cho phiên chưa xác thực lại |

QA-03 đã phân tích ở REL-01. P3AccountApiTests.cs:189–231 có kiểm tra hai phiên và DB khi đổi mật khẩu. P2 có dùng DateTime.UtcNow với khoảng cách phút để dựng trạng thái. Không thấy Task.Delay hay Thread.Sleep trong tests/identity/*.cs. Chưa có bằng chứng phụ thuộc thứ tự suite. Không quy lỗi chỉ dựa vào việc dùng đồng hồ thật.

## REL-06 · Đối chiếu hợp đồng

A = docs/identity/api-contract.md, S = docs/identity/session-rbac.md, H = docs/identity/migration-handoff.md, B = docs/contract/backend-contract.md, I = docs/contract/integration.md. Dòng mô tả riêng F0 được giữ làm lịch sử. Cần phân biệt với các nhãn “hiện tại”. Các dòng ngoài kiểm tra runtime ở trên dựa trên source.

| Chức năng | Tài liệu | Implementation | Sai lệch và đề xuất | Owner |
|---|---|---|---|---|
| Register | A:3,11–12,23 gọi F0 hiện tại, P2 mô tả 202 | AuthController:35–79, 202 không phiên | Đánh dấu F0 lịch sử, P2 hiện hành | TV1 |
| Verify | A:24,152, 204 hoặc 400 | AuthController:81–88, EmailVerificationService:18 TTL 30 phút | Khớp, cập nhật trạng thái triển khai S:76 | TV1 |
| Resend | A:25 có 429, A:153 nói luôn 202 | AuthController:89–100 trả 202, 429 resend_cooldown, 503 mail_unavailable | Liệt kê ngoại lệ cùng điều kiện | TV1 |
| Bootstrap | B:103,114 và I:16 còn ghi lỗi, S:151 ghi stdin | Program.cs:122, BootstrapAdmin.cs:17–28 đọc cấu hình, Testing chạy được | Chốt nguồn cấu hình và mã thoát | TV1/TV3 |
| UserResponse | A:79–84 có 7 field | Contracts/UserResponse.cs:8–19 khớp, Role nullable | Ghi rõ nullable | TV1 |
| Profile | A:86–92 ví dụ rút gọn | ProfileResponse.cs:6–23 thêm createdAt, updatedAt, emailConfirmed, hasPassword, role | Ghi đầy đủ DTO | TV1 |
| Password | A:33, 204 thu hồi mọi phiên | AuthController:218 trở đi, sai mật khẩu 400 invalid_current_password, thiếu hash 400 dạng chuỗi | Phân biệt đổi và đặt lần đầu | TV1 |
| Admin Users | A:34–42, S:76 nói chưa có endpoint | AdminUsersController và AdminWrites có list, chỉnh sửa, reset, soft delete | Cập nhật S, mô tả cả 503 sau khi reset đã commit | TV1 |
| Admin Roles · QA-12 | A:142–143 mặc định code desc | AdminQueryService.cs:67 mặc định code asc. P4AdminApiTests.cs:128–133 đòi Admin trước. GET không query trả Admin rồi User | TL chốt chiều mặc định, thống nhất test, API và tài liệu | TV1/TL |
| Google OAuth | I:24 ghi chưa có, A:30 mô tả start | IdentityModule:59–92 có handler, GoogleAuthController:47–166 có config/start/complete | Ghi rõ có điều kiện cấu hình, 503 và callback | TV1/TV3 |
| Linking | A:155 chỉ nêu nguyên tắc | GoogleAuthController:170–225,276–286, GET/POST/DELETE link, xác thực lại trong 5 phút | Thêm endpoint và 403 reauth_required, 409 last_login_method | TV1 |
| Passwordless | A:156 proof 5 phút | GoogleAuthController:227–270 có setup-start, setup, thu hồi phiên | Bổ sung flow và 400 proof_invalid/setup_failed | TV1 |
| Migration | H:11,142 yêu cầu false, chuỗi rỗng, trạng thái pending | Đã có P5, 21 CHECK chạy được, QA-01/02 chưa sửa | Giữ quyết định TL, sửa code ở nhánh phụ trách và cập nhật trạng thái nghiệm thu | TV3 |
| Backfill | H:22–26 SearchKey, idempotent | IdentityBackfill và hai vòng snapshot qua | Giữ yêu cầu chạy trước startup | TV1 |
| Session | S:49–51, A:64, 8 giờ và 401 | SessionService:13, SessionValidator:62–78, SessionCookieEvents, cookie không sliding | Khớp vòng đời cơ bản. Cần chốt thứ tự khi concurrent setup | TV1 |
| HTTP error | A:49–74 và bảng endpoint | Login phân biệt 401/403, verify 400, resend 429/503, profile 409 stale_version | Bổ sung mã lỗi chi tiết còn thiếu theo từng endpoint | TV1 |

## Giới hạn

Không kiểm Google, SMTP hay dữ liệu production. Không sửa hợp đồng gốc. Chưa có bằng chứng chuỗi REL-02 hoàn tất trên DB upgrade thật. Chưa xác nhận tất định thời điểm 401 của QA-03. Cần chạy lại trên SHA đã sửa sau khi TV3 xử lý QA-01/02 và TL chốt cách hiển thị tác giả legacy.

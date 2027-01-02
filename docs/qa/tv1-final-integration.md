# TV1 Final Integration · Cursor Batch 02 + Codex QA

**READY FOR TV1 REVIEW — SYSTEM INTEGRATION STILL BLOCKED**

Merge local trên integration/tv1-final. Parent thứ nhất `21b04f9da42a538ce145cd8773853ba19510e86d` của fix/tv1-audit-r2. Parent thứ hai `05e23b96ea464a030c8e38eba3db8f0a28c706f5` của test/tv1-integration-audit. Merge-base `1a558c8bf11a49cacfb3cb22d4fbae46230b8771`. Hai nhánh có lần lượt 3 và 9 commit riêng.

## Phạm vi và cách giải quyết

- Cursor 6352350 lưu Admin và bản ghi xác minh trong cùng giao dịch, phân biệt lỗi thông báo sau commit, chuẩn hóa lỗi callback và giới hạn phân trang. 21b0457 cập nhật migration F0, callback SPA, cảnh báo reset và fixture. 21b04f9 bổ sung regression giao dịch, pagination, callback và đồng hồ điều khiển.
- Codex đóng góp kiểm thử migration trên SQLite thật, kiểm tra xuyên module, fixture lifecycle, đồng bộ cạnh tranh, tài liệu P1–P5 và báo cáo 04A, 04B, Final Repair. Ba báo cáo cũ được giữ nguyên theo SHA gốc.
- Conflict scripts/smoke-api.py được đối chiếu theo ba stage. Dùng fixture PasswordHasher và hai user ID không liên tục của Codex. Gộp resend và verify của Cursor vào scripts/integration/legacy.py, kiểm DB trước và sau xác minh, chỉ gửi một lần. So cả ID và hash theo email sau migrate lại. Giữ kiểm tra CRUD, ownership, snapshot, admin, phiên và health.
- scripts/integration/workflows.py kiểm sort Roles mặc định và tạo Admin thật. Khi sender hoạt động, kiểm một verification chờ rồi dùng thư Testing để xác minh và login. Khi outbox tạm không ghi được, tạo Admin trả 201 kèm X-Notification-Warning và còn đúng một verification chờ. Reset đã commit trả 200 với passwordChanged=true, notificationSent=false và password_changed_mail_unavailable. Kiểm phiên đích bị thu hồi, Version tăng một lần và mật khẩu mới dùng được. Không tự gửi lại PUT. Ca 409 stale_version riêng của Cursor vẫn được giữ để kiểm thao tác có phiên bản cũ.
- Conflict tests/identity/GoogleSetupAtomicityTests.cs giữ năm vòng độc lập, xử lý cookie và kiểm UpdatedAt của Cursor. Dùng gate MVC của Codex sau xác thực. Mỗi cặp bắt buộc một 204 xóa cookie đăng nhập và một 400 proof_invalid hoặc setup_failed. Request mới sau thu hồi phải là 401 session_invalid. So hash bằng PasswordHasher, Version 1→2, UpdatedAt với TimeProvider, tài khoản, liên kết và số phiên. Rollback dùng ảnh chụp trước lỗi và DbContext mới. Không chấp nhận 401 trong cặp cạnh tranh.
- tests/identity/P5GoogleAuthTests.cs auto-merge đã được rà thủ công. Giữ ca link và unlink riêng cùng provider giả, giữ việc bỏ helper reflection không dùng. Bổ sung kiểm tra profile và hasPassword sau unlink, linked=false và canUnlink=false. Các test riêng của Cursor vẫn kiểm callback chỉ có mã công khai, mốc hết hạn và phân trang vượt Int32.
- Sáu tài liệu trong docs/identity được đồng bộ. Không thay đổi production, frontend, migration, snapshot, config Vite, package hoặc test UI so với Cursor.

## Kết quả kiểm thử

Chạy trên bản sao trong /tmp, so byte các file liên quan với bản stage. Testing, DB tạm, cổng riêng, provider giả, không dùng Google hoặc SMTP thật. Log và TRX tạm trong `/tmp/tmp.1N2YRt1f1s`. UI dùng production và tests/identity/ui giống hệt Cursor. Hai lượt smoke bật AUDIT_UI=1, dùng bản script đã giải quyết conflict.

| Hạng mục | Kết quả | Exit |
|---|---|---|
| Backend Release | Build thành công, 0 warning | 0 |
| Identity | 245/245 | 0 |
| Blog | 7/7 | 0 |
| Services | 10/10 | 0 |
| EF has-pending-model-changes | Không pending | 0 |
| npm ci, lint, build | Qua cả ba | 0 |
| Playwright tests/identity/ui, 1 worker | 40/40 | 0 |
| npm run test:browser | PASS | 0 |
| Google concurrency riêng | 30/30 tiến trình, 150 cặp | 0 |
| P4 lifecycle | 3 × 14/14, mỗi TMPDIR còn 0 SQLite/WAL/SHM | 0 |
| Smoke Kestrel lượt 1 và 2 | 215 HTTP mỗi lượt, FAIL tại MIG-03 do QA-02 | 1 mỗi lượt |

TRX Counters của ba suite chính có 262 passed, 0 failed, 0 notExecuted. Identity có 245 testId riêng. Ba cặp Theory P16 có tên hiển thị trùng nhưng dữ liệu đầu vào và ID khác nhau. So với Cursor 241, Codex thêm hai IntegrationAuditReliability, một P4 sort và tách một P5 thành hai. So với Codex 216, Cursor thêm 6 pagination, 5 AdminWrites, 15 controlled clock và 3 callback. Không cộng các lượt chạy riêng vào tổng. Identity còn 6 warning cũ EF1002, xUnit1031 và xUnit2013. EF cảnh báo SQL trong khi rebuild và PRAGMA ngoài transaction. Không kiểm phục hồi khi mất điện giữa migration.

## Quyết định theo bằng chứng

| ID | Trạng thái | Kết quả |
|---|---|---|
| QA-01 | PASS trên F0 upgrade | EmailConfirmed=false, login 403 email_unconfirmed, resend 202, verify 204, login mật khẩu gốc 200. Không dùng bản đối chứng. Không suy rộng cho DB đã áp dụng migration cũ |
| QA-02 | OPEN · TV3 | Migration 20261228123905_P5GooglePasswordlessAndExternalLogins.cs dòng 97–100 vẫn ghép DisplayName và Email thay vì để rỗng. Cả hai user 17 và 308 vi phạm trước backfill ở cả hai lượt. CLI sau đó chuẩn hóa đúng, chạy lại không đổi |
| QA-03 | PASS | Cả hai thứ tự HTTP qua kiểm tra, không retry |
| QA-04 | OPEN · TV2/TV3 | API và Chromium cho thấy email fixture cũ trên thẻ lẫn trang chi tiết khi chưa đăng nhập. Bài mới giữ snapshot và ownership đúng. Chưa có quyết định xử lý dữ liệu lịch sử |

Mỗi lượt đều qua fresh và upgrade F0, 21 CHECK trên mỗi DB, foreign_key_check, integrity_check, seed và history. Giữ nguyên assertion SearchText theo quyết định TL. Chỉ QA-02 gây exit 1. QA-04 là quan sát được ghi nhận riêng. TV3 cần xử lý bước khởi tạo SearchText. TV2/TV3 cần thống nhất cách hiển thị tác giả lịch sử với TL. Chưa có lỗi TV1 mới chưa giải thích.

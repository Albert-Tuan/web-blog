# TV1 Final Repair · READY FOR TV1 INTEGRATION

Phạm vi kết luận là test và tài liệu Identity trên `test/tv1-integration-audit`. Chưa nghiệm thu nâng cấp F0 hay phát hành toàn hệ thống. Baseline `fa7a00c65956bc69e06d9a76d056e697ed50c35d` giữ nguyên các commit 04A và 04B. Nhánh local fix/tv1-audit-r1 ở 1a558c8 và worktree Cursor sạch khi kiểm tra read-only. Không đồng bộ source.

## Kết quả theo vấn đề

| ID | Nguyên nhân và thay đổi | Bằng chứng |
|---|---|---|
| QA-03 | Task.WhenAll không xác định lúc xác thực. GoogleSetupAtomicityTests.cs thêm SetupGate tại action filter sau Authorize cho đúng ca cạnh tranh, kiểm request sau thu hồi riêng | Từ 18/20 ở [04B](tv1-reliability-04b.md) lên 30/30. Kiểm PasswordHasher, Version 1→2, trạng thái tài khoản, liên kết, không phát sinh verification và không còn phiên |
| QA-05 | P16SchemaTests.cs từng gọi file F0 là snapshot hiện hành. Đổi tên P16-14 và chú thích, giữ nguyên assertion | 52/52 P16. Không thay thế kiểm tra migrate thật |
| QA-06 | Cờ khóa có thể che tác động của xóa mềm. IntegrationAuditReliability.cs cô lập DeletedAt khi active, kiểm Version và UpdatedAt không đổi sau verify/resend bị từ chối hoặc bỏ qua. P4AdminApiTests.cs kiểm DELETE thực từ active có phiên | Sau DELETE, IsActive=false, DeletedAt=UpdatedAt mới, Version 4→5, phiên đích hết, chi tiết 404 |
| QA-07 | P3AccountApiTests.cs gọi BootstrapAdmin.RunAsync trong DI nhưng tên cũ nói CLI. Đổi thành service | 5/5 nhóm Bootstrap. CliTaskTests kiểm tiến trình thiếu cấu hình. Thành công qua DLL, outbox, verify và admin-login đã có ở [04A](tv1-integration-audit.md) |
| QA-08 | Helper tạo P11Host trước khi chuyển ownership. P4AdminApiTests.cs đặt await using trước startup, dispose client phụ. P11Host.cs dispose factory gốc sở hữu factory con và client, dọn đúng DB và sidecar trong finally | 04B còn 7 SQLite. Ba TMPDIR mới đều còn 0 DB, 0 WAL và 0 SHM sau 14/14 mỗi lượt. Không còn tiến trình test hay host của lượt chạy |
| QA-09 | Kiểm tập phiên rỗng trước đây có thể qua khi đích chưa login. P4AdminApiTests.cs đăng nhập hai Admin bằng client riêng, kiểm DB mỗi bên đúng một phiên trước reset | Đích còn 0 phiên, Version 2 và me 401. Người gọi còn 1 phiên và me 200. Fake mail chỉ chứng minh người nhận. Smoke 04B đã kiểm login mới trên Kestrel |
| QA-10 | Biến UpdatedAt sau lỗi chưa được so với trước lỗi. GoogleSetupAtomicityTests.cs lưu trạng thái trước khi bật fault, mở DbContext mới sau rollback | 9/9 nhóm rollback. So timestamp, hash, Version, IsActive, DeletedAt, RoleId, EmailConfirmed, verification và đúng phiên ban đầu với hạn cũ |
| QA-11 | P5GoogleAuthTests.cs lặp login có cùng điều kiện. Tách ca liên kết sau một login local với provider giả và ca gỡ có sẵn liên kết cùng mật khẩu | P5 qua cả ba lượt. Kiểm phản hồi, chủ và subject của liên kết, gỡ xong còn mật khẩu |
| QA-12 | Mặc định desc dùng chung trong tài liệu cũ lệch TL và source. Đồng bộ Roles code asc, Users/Admins createdAt desc | P4 kiểm mặc định, code và memberCount hai chiều, phân trang cỡ 1 khi bằng 3–3, Id cùng chiều. Không tìm thấy bản Spec v1.2 độc lập để đối chiếu |

### Hai thời điểm trong QA-03

GoogleAuthController.cs:250–270 yêu cầu Authorize trước action. Nếu cả hai đã qua xác thực, chỉ một 204. Request còn lại trả 400 proof_invalid nếu bằng chứng không còn hợp lệ hoặc 400 setup_failed khi service từ chối ghi. GoogleAccountService.cs:176–207 lưu thay đổi và thu hồi phiên trong cùng transaction. Request mới sau commit bị từ chối 401 session_invalid trước action theo SessionCookieEvents và hợp đồng phiên. Gate đợi đủ hai request với thời hạn hữu hạn, không dùng sleep hay retry. Không cho phép 401 ở cặp đã qua xác thực. Đây là hai thứ tự được kiểm soát, không phải trace hồi tố hai lỗi cũ.

## Regression

Chạy trên bản sao git archive tại `/tmp/tmp.LTd63gnd7l`, so nội dung file test đã chạy với file commit. SDK 10, môi trường Testing, SQLite tạm. Cả build backend và các lệnh test hoàn tất với exit 0. Đếm từ TRX Counters.

| Bộ | Lượt | Qua / tổng | Failed / notExecuted |
|---|---:|---:|---:|
| Identity | 1 | 216/216 | 0/0 |
| Blog | 1 | 7/7 | 0/0 |
| Services | 1 | 10/10 | 0/0 |
| Google concurrency riêng | 30 | 30/30 | 0/0 |
| P5GoogleAuthTests, GoogleSetupAtomicityTests và Google_setup_from_two | 3 | 48/48 | 0/0 |
| P4AdminApiTests | 3 | 42/42 | 0/0 |
| P16SchemaTests | 1 | 52/52 | 0/0 |
| Bootstrap | 1 | 5/5 | 0/0 |
| rolls_back hoặc rollback | 1 | 9/9 | 0/0 |

Regression chính 233/233. Tổng 44 TRX với 436 lượt qua gồm các lần lặp và hai lần kiểm tra sơ bộ (2 và 15). Không cộng lượt lặp vào số test của suite. Thư mục tạm chứa results, TRX và log từng lượt. Có thể chạy lại theo [test-plan](../identity/test-plan.md) bằng bộ lọc FullyQualifiedName và TMPDIR mới cho mỗi tiến trình.

Backend, Blog và Services không có warning build. Identity giữ nguyên 6 warning từ baseline, không suppress. EF1002 ở P11AccountStateTests.cs:90,101 và P12FailureTests.cs:36. xUnit1031 ở P11RegisterApiTests.cs:31. xUnit2013 ở P2EmailVerificationTests.cs:203,210. Không có warning mới.

## Tài liệu và bàn giao

Cập nhật README, api-contract, schema, session-rbac, migration-handoff và test-plan dưới docs/identity. Không thay đổi production hay scripts. Không chạy lại smoke Kestrel, browser hoặc dịch vụ ngoài trong lượt này. Không suy ra trạng thái production sau khi Cursor thay đổi.

- Cursor TV1 chưa có lỗi production mới được chứng minh trong phạm vi sửa test. Khi tích hợp cần chạy lại trên SHA ghép.
- TV3 giữ QA-01 (EmailConfirmed=false khi không có bằng chứng) và QA-02 (SearchText rỗng trước backfill). Hai vấn đề vẫn chặn upgrade thật.
- TV2/TV3 giữ QA-04 về email lịch sử trong Post.Author. Giữ AuthorId và snapshot cho bài mới.
- TL cập nhật docs/contract/backend-contract.md và integration.md về bootstrap, Google handler và phụ thuộc mail. Ghi mặc định Roles code asc trong frontend-contract.md và mục D18 của changes.md. Chưa nghiệm thu Google hay SMTP thật.

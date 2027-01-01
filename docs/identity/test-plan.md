# Kiểm thử Identity P1–P5

## Chạy từ thư mục gốc

Cần .NET SDK 10, NuGet và công cụ EF theo manifest. Smoke HTTP cần Python 3 và SQLite. Browser cần Node, npm, Playwright và Chromium. Dùng bản sao làm việc riêng và cấu hình Testing, không cung cấp tài khoản hoặc cấu hình dịch vụ thật.

```bash
dotnet tool restore
dotnet build backend/WebBlog.Api
out=$(mktemp -d)
TMPDIR="$out" dotnet test tests/identity/Module.Tests.csproj --logger trx --results-directory "$out"
TMPDIR="$out" dotnet test tests/identity/Module.Tests.csproj --filter FullyQualifiedName~P4AdminApiTests --logger trx --results-directory "$out"
python3 -B scripts/smoke-api.py
npm ci
npx playwright install chromium
npm run test:browser
```

Mỗi lượt đo lifecycle dùng một TMPDIR mới. Sau khi tiến trình kết thúc, kiểm tra file SQLite và sidecar còn lại. Đọc Counters trong từng TRX. Không tính trùng các lượt chạy riêng vào tổng suite. Smoke API báo lỗi khi upgrade còn vi phạm hợp đồng dù các request độc lập vẫn chạy xong.

## Phạm vi bằng chứng

| Tầng | Điểm vào và giới hạn |
|---|---|
| Service | P3AccountApiTests gọi BootstrapAdmin.RunAsync với DI tự dựng để kiểm tính lặp lại. IntegrationAuditReliability kiểm cạnh tranh giữa hai phiên ở service. Không kiểm wiring tiến trình. |
| HTTP trong tiến trình | P11Host tạo SQLite riêng bằng EnsureCreated và dùng WebApplicationFactory. P2 kiểm mail fake, P3 kiểm tài khoản, P4 kiểm quản trị. Các client của cùng ca dùng chung server. |
| Google | P5GoogleAuthTests dùng provider giả loopback. GoogleSetupAtomicityTests đồng bộ ở action filter sau xác thực, tách 400 trong action khỏi 401 sau thu hồi. Ca lỗi đọc lại rollback bằng DbContext mới. |
| Schema và migration | P16 kiểm EnsureCreated và đọc mã F0 lịch sử. Smoke API chạy EF thật trên DB fresh và upgrade, so dữ liệu và ghi thử từng CHECK. Một bản sao có chỉnh trạng thái chỉ chứng minh bước sau của REL-02. |
| CLI | CliTaskTests chạy tiến trình, gồm bootstrap thiếu cấu hình. Smoke chạy DLL với bootstrap-admin, đọc thư Testing, xác minh và admin-login. |
| Browser | npm run test:browser kiểm đường đi SPA trên schema EnsureCreated. Dùng AUDIT_UI=1 với smoke API để kiểm giao diện trên DB nâng cấp. |

P4 kiểm phân trang Roles với code tăng dần mặc định, cả hai chiều code và memberCount, bao gồm hai trang có số thành viên bằng nhau. Ca xóa qua API bắt đầu từ tài khoản hoạt động. Ca dữ liệu đặc biệt trong IntegrationAuditReliability giữ IsActive=true để kiểm riêng DeletedAt.

**Kiểm thử Batch 02** — AdminWritesRegressionTests kiểm tạo Admin và các kết quả gửi thư sau commit, AdminPaginationOverflowTests kiểm biên offset. GoogleCallbackRegressionTests kiểm mã lỗi công khai. ControlledClockExpirationTests dùng đồng hồ điều khiển để kiểm đúng thời điểm hết hạn. GoogleSetupAtomicityTests dùng host mới ở mỗi vòng, kiểm timestamp, mật khẩu, cookie và phiên. Smoke Kestrel kiểm QA-01 trên upgrade thật. Khi mô phỏng lỗi gửi thư, smoke chỉ tạm thay thư mục outbox của chính fixture bằng một file rồi phục hồi trong finally.

**Chưa nghiệm thu** — Google và SMTP thật, QA-02 trước backfill và QA-04 hiển thị email lịch sử. Xem [04A](../qa/tv1-integration-audit.md) và [04B](../qa/tv1-reliability-04b.md).

## Phụ lục kế hoạch lịch sử

Mã ca, ký hiệu ✔/➕, cột HEAD và ghi chú chưa chạy bên dưới thuộc kế hoạch từng mốc P1. Chúng không phản ánh kết quả P2–P5 hiện tại. U là unit, API là tích hợp HTTP, DB kiểm dữ liệu, UI là Playwright, MANUAL/REAL cần xác minh riêng.

## Ánh xạ F/I/G

| Mã | Yêu cầu gốc | Ca trong tài liệu | Mức | Kết quả |
|---|---|---|---|---|
| F03 | Auth cũ + phiên thật | T-F03-1..3 | API | ✔ một phần |
| F04 | Trình duyệt Identity | T-F04-1..4 | UI | ✔ một phần |
| F09 | Ghép Program/EF/CLI | T-F09-1..4 | API/CLI | ✔ một phần |
| F10 | Nghiệm thu develop | T-F10-1 | MANUAL | CHƯA CHẠY |
| I01 | Register 202, me 401, chặn chưa xác nhận | T-I01-1..3 | API/REAL | ➕ |
| I02 | Token gửi lại/hết hạn/đồng thời | T-I02-1..4 | API | ➕ |
| I03 | Login, refresh, hai tab, logout | T-I03-1..4 | API/UI | ✔ một phần |
| I04 | Hồ sơ, đổi mật khẩu | T-I04-1..4 | API/UI | ➕ |
| I05 | Google và liên kết | T-I05-1..4 | MANUAL/REAL | ➕ |
| I06 | Admin thêm Admin, đổi mật khẩu, role, khóa, xóa | T-I06-1..4 | API | ➕ |
| I07 | 403, hai Admin cạnh tranh, phiên không sống lại | T-I07-1..4 | API/DB | ➕ |
| I08 | Bộ lọc, hai trang, không lộ hash | T-I08-1..4 | API | ➕ |
| I09 | Mail giả, Google handler test, SQLite tạm, policy thật | T-I09-1..2 | API | ✔ policy thật, ➕ mail |
| G01 | Migrate, backfill, bootstrap, xác nhận, admin login | T-G01-1 | MANUAL | CHƯA CHẠY |
| G02 | An đăng ký, Bình Google, tìm kiếm | T-G02-1 | MANUAL | CHƯA CHẠY |
| G03 | Chi ẩn bài, khóa/mở An | T-G03-1 | MANUAL | CHƯA CHẠY |
| G05 | Đổi role, xóa tài khoản thử, lịch sử còn | T-G05-1 | MANUAL/DB | CHƯA CHẠY |
| G06 | Danh sách nhiều trang, filter/sort/reset | T-G06-1 | UI | CHƯA CHẠY |
| G08 | Restart, URL trực tiếp, HTTPS | T-G08-1 | MANUAL | CHƯA CHẠY |
| G09 | Nâng DB từ f19da53, backfill, khôi phục | T-G09-1..2 | DB | CHƯA CHẠY |

## Ca chi tiết

Mọi ca dưới đây CHƯA CHẠY. Cột "Mong đợi" ghi HTTP và trạng thái DB.

### Migration và backfill (D20)

| ID | Tiền điều kiện | Thao tác | Mong đợi HTTP | Mong đợi DB | Mức | Phụ trách |
|---|---|---|---|---|---|---|
| T-M-1 | DB trống | `--task migrate` | CLI exit 0 | Roles (1,2) seed; bảng mới; không dòng Users | API/DB | TV3 |
| T-M-2 | DB có user cũ (hash, không role) | `--task migrate` | exit 0 | User cũ: RoleId 1, IsActive 1, EmailConfirmed 0, DisplayName `Thành viên {id}`, Version 1, PasswordHash giữ; bài giữ AuthorId | DB | TV3 |
| T-BF-1 | Sau T-M-2 | Chạy Identity backfill **hai lần** | exit 0 | Lần 2 không đổi dòng nào; SearchText khớp `SearchKey.From` | DB | TV1 |
| T-BF-2 | Backfill bị ngắt giữa chừng | Kill rồi chạy lại | exit 0 | Hoàn tất; không nhân đôi; không reset quyền | DB | TV1 |
| T-BF-3 | SearchText đã điền sẵn (đúng) | Chạy backfill | exit 0 | Không ghi đè giá trị đúng | DB | TV1 |
| T-BF-4 | User đã xác nhận trước khi chạy lại | Backfill | exit 0 | EmailConfirmed vẫn 1 | DB | TV1 |
| T-BF-5 | Admin đã bootstrap trước khi chạy lại | Backfill | exit 0 | Role Admin, IsActive không đổi | DB | TV1 |
| T-BF-6 | Có user bị khóa và user xóa mềm | Backfill | exit 0 | IsActive/DeletedAt giữ nguyên | DB | TV1 |
| T-BF-7 | Phiên mới cấp sau nâng cấp | Backfill | exit 0 | Không phiên nào bị xóa | DB | TV1 |
| T-M-3 | Tài khoản tạo giữa P1 và P2 | Chạy bước chuyển P2 | – | Dòng `EmailConfirmed=0` được xử lý một lần; không đụng user đã xác nhận | DB | TV1/TV3 |

### Phiên, profile, 401/403 (D19)

| ID | Tiền điều kiện | Thao tác | Mong đợi HTTP | Mong đợi DB | Mức | Phụ trách |
|---|---|---|---|---|---|---|
| T-S-1 | User đăng nhập | me, refresh tab 2, logout | 200; tab 2 đồng bộ; me 401 `session_invalid` | Phiên hiện tại bị xóa | API/UI | TV1 |
| T-S-2 | – | Logout hai lần | 204, 204 | – | API | TV1 |
| T-S-3 | User bị khóa | Request member/admin | 401 `session_invalid` | Cookie thu hồi; mở khóa vẫn phải login | API | TV1 |
| T-S-4 | User hợp lệ vào admin | Request admin | 403 `forbidden` | Không đăng xuất | API | TV1 |
| T-S-5 | Mạng lỗi | Client | UI hiện lỗi | Không cấp Admin từ cache | UI | TV1 |
| T-S-6 | Đổi tên | Login lại | 200 | `Name` claim = DisplayName mới | API | TV1 |
| T-S-7 | Hai tab | Tab A logout | Tab B về login | – | UI | TV1 |
| T-S-8 | Sai mật khẩu | Login | 401 `invalid_credentials` | Không tạo phiên | API | TV1 |
| T-S-9 | Email không tồn tại | Login | 401 `invalid_credentials` | – | API | TV1 |
| T-S-10 | Tài khoản khóa | Login | 401 `invalid_credentials` | – | API | TV1 |
| T-S-11 | Tài khoản xóa mềm | Login | 401 `invalid_credentials` | – | API | TV1 |
| T-S-12 | Đúng mật khẩu, chưa xác nhận | Login | 403 `email_unconfirmed` | Không tạo phiên | API | TV1 |
| T-S-13 | Vừa khóa vừa chưa xác nhận | Login | 401 `invalid_credentials` (không phải `email_unconfirmed`) | – | API | TV1 |
| T-S-14 | Chưa xác nhận, sai mật khẩu | Login | 401 `invalid_credentials` | – | API | TV1 |
| T-S-15 | User hợp lệ | Admin-login | 403 `admin_required` | Không phiên | API | TV1 |

### Chuỗi và query (D17, D18)

| ID | Tiền điều kiện | Thao tác | Mong đợi HTTP | Mong đợi DB | Mức | Phụ trách |
|---|---|---|---|---|---|---|
| T-N-1 | Email `" a@example.test "` | Register | 201/202 theo pha | Email trim; NormalizedEmail `A@EXAMPLE.TEST`; unique đúng | API | TV1 |
| T-N-2 | Hai email khác dạng Unicode NFC/NFD | Register lần lượt | Theo hành vi hiện tại; ghi nhận nếu không gộp | NormalizedEmail theo `Trim+Upper`, không SearchKey | API | TV1 |
| T-N-3 | DisplayName `" ế"` tổ hợp | Tạo/đọc | 200 | Lưu dạng NFC đã trim | API | TV1 |
| T-N-4 | Search tiếng Việt `ế`/`Ế`/tổ hợp | users/roles search | 200 | Cùng kết quả | API | TV1 |
| T-Q-1 | – | `sort=f`, `sortBy=foo` | 400 với `sort`, 400 với `sortBy=foo` | – | API | TV1 |
| T-Q-2 | Nhiều dòng cùng cột sort | `sortBy=createdAt&sortOrder=desc` | 200 | Thứ tự ổn định theo Id cùng chiều | API | TV1 |
| T-Q-3 | – | `pageSize=0`, `pageSize=51` | 400 | – | API | TV1 |
| T-Q-4 | roles hai dòng | `pageSize=1` qua hai trang | 200 | Đủ hai role, không trùng | API | TV1 |

### Admin cuối cùng, version, concurrency (D21)

| ID | Tiền điều kiện | Thao tác | Mong đợi HTTP | Mong đợi DB | Mức | Phụ trách |
|---|---|---|---|---|---|---|
| T-A-1 | Hai Admin A,B | A khóa B và B khóa A đồng thời trên **hai kết nối cùng DB test** | Ít nhất một request thành công; request sau 401 `session_invalid` hoặc 409 `last_admin`; không mất cả hai Admin | Còn ≥1 Admin đăng nhập | API/DB | TV1 |
| T-A-2 | Admin A | A tự khóa/hạ/xóa | 400/409 | Không đổi | API | TV1 |
| T-A-3 | Bản ghi version 3 | Gửi version 2 | 409 `stale_version` | Không đổi | API | TV1 |
| T-A-4 | Transaction lỗi sau cập nhật, trước thu hồi phiên | Gây lỗi | 500/503 | Rollback: user và phiên nguyên | DB | TV1 |
| T-A-5 | Admin cuối | Xóa Admin cuối | 409 `last_admin` | Không đổi | API | TV1 |
| T-A-6 | Hai Admin cùng sửa một tài khoản C | Gửi đồng thời | Người hai 409 `stale_version` | Version tăng một lần | API | TV1 |
| T-A-7 | Writer khác giữ lock lâu | Gửi thao tác admin | Retry giới hạn, hết lượt **503** | Không ghi dở | API | TV1 |
| T-A-8 | SQLite tạm trong bộ nhớ, bảng fixture riêng | Giữ reader đọc dở; `DROP TABLE` bảng fixture trên cùng connection | – | `SQLITE_LOCKED` mã 6 (nếu provider trả mã); đóng reader rồi `DROP TABLE` lại thành công | DB | TV1 |

Chỉ T-A-1, T-A-6 và T-A-7 dùng chung một file DB test cho hai kết nối; các ca khác DB riêng. (Đính chính: trước đây ghi thiếu T-A-7, vốn cần writer độc lập giữ lock trên cùng DB với service.)

T-A-8 là **provider-level test** kiểm hành vi SQLite/EF khi `SQLITE_LOCKED` (mã 6), không phải kiểm thử nghiệp vụ Admin cuối. Kịch bản: SQLite database tạm trong bộ nhớ → tạo bảng fixture riêng → mở reader đọc dở, chưa đóng → `DROP TABLE` bảng fixture trên cùng connection → xác nhận `SQLITE_LOCKED` (mã 6 nếu provider trả về) → đóng reader → `DROP TABLE` lại thành công. Technical Leader đã thử trực tiếp trên SQLite 3.55.0: `ALTER TABLE ADD COLUMN` và `ALTER TABLE RENAME COLUMN` với reader mở **thành công**, chỉ `DROP TABLE` với reader đọc dở mới trả `SQLITE_LOCKED (6)`. Vẫn cần kiểm chứng lại với `Microsoft.Data.Sqlite` khi triển khai. Chưa viết test code ở lượt này.

### Register, token, mail, Google

| Mã | Tiền điều kiện | Thao tác | Mong đợi | Mức | Phụ trách |
|---|---|---|---|---|---|
| T-R-1 | P1 | Register | 201 + cookie (giữ) | API | TV1 |
| T-R-2 | P2 | Register | 202, không cookie, me 401 | API | TV1 |
| T-R-3 | P2 | Login trước xác nhận | 403 `email_unconfirmed` | API | TV1 |
| T-R-4 | Token đã dùng/hết hạn | Verify | 400 `verification_invalid` | API | TV1 |
| T-R-5 | Hai verify đồng thời | Gửi song song | Chỉ một thành công | API | TV1 |
| T-R-6 | Gửi lại trước 60s | Resend | 429 | API | TV1 |
| T-R-7 | SMTP lỗi sau commit | Register | 503 `mail_unavailable`, không user thứ hai | API | TV1 |
| T-R-8 | Google trùng email local | Login Google | Bắt login local rồi liên kết, không tự ghép | MANUAL | TV1/TV3 |
| T-R-9 | Admin login site vs API | `/admin/login` + `/api/auth/admin-login` | Chỉ Admin nhận phiên | API/UI | TV1 |

T-R-8/T-G02 cần Google thật hoặc handler test: phân biệt rõ provider giả với bằng chứng thật.

### Route collector và host Playwright

| Mã | Tiền điều kiện | Thao tác | Mong đợi | Mức | Phụ trách |
|---|---|---|---|---|---|
| T-P-1 | TV2 đã nối manifest | Truy cập /account | Bảo vệ đúng **một** lần; chuyển login giữ query | UI | TV2/TV1 |
| T-P-2 | API chạy, Vite thoát sớm | `startServers` | Ném lỗi rõ; không sót PID/thư mục tạm | U | TV1 |
| T-P-3 | Test kết thúc bằng signal | Ctrl-C | Host dọn child và thư mục, thời gian chờ có giới hạn | U | TV1 |
| T-P-4 | Browser smoke chung | `npm run test:browser` | Chờ TV3 xác nhận lại (hiện FAIL đã biết) | UI | TV3 |

Không yêu cầu xóa tiến trình có sẵn từ lượt trước.

### Danh sách quản trị

| Mã | Tiền điều kiện | Thao tác | Mong đợi | Mức | Phụ trách |
|---|---|---|---|---|---|
| T-L-1 | Dữ liệu > pageSize | users/admins/roles qua trang | Đúng số, ổn định | API | TV1 |
| T-L-2 | Từ khóa tiếng Việt có dấu | Search `ế`/`Ế`/tổ hợp | Cùng kết quả | API | TV1 |
| T-L-3 | Trang ngoài phạm vi | page=99 | items rỗng | API | TV1 |
| T-L-4 | Roles pageSize=1 | Đổi trang theo code và memberCount | Mặc định code asc. Khi bằng nhau dùng Id cùng chiều. | API | TV1 |
| T-L-5 | UI | Đổi filter/sort, back/forward, reset | URL khôi phục đúng | UI | TV2/TV1 |

## Đối chiếu lịch sử theo từng mốc

Các giới hạn trong từng mục ghi nhận phạm vi ở thời điểm mốc đó. Xem bảng đầu trang để chọn suite hiện hành.




### Đối chiếu P1.2 (D28) · mức đã chứng minh

Ca xUnit P12-01..08 nằm trong `tests/identity/P12*Tests.cs`; đây là mức thật đã chạy, không phải ca `T-` thiết kế.

| Ca thiết kế | Mức đã chứng minh ở P1.2 | Ghi chú |
|---|---|---|
| T-BF-1 | Một phần: backfill hội tụ trên DB `EnsureCreated`; lần 2 ghi 0 dòng (P12-02/03/04, CliTaskTests). | Chưa chứng minh trên DB sau T-M-2 (nâng cấp DB cũ) — cần migration TV3. |
| T-BF-2 | Một phần: mô phỏng lỗi và hủy ở service (P12-05), **không** kill tiến trình CLI. | Không gọi là đã kill CLI. |
| T-BF-3 | Có: dòng đã đúng không bị ghi lại (trigger đếm UPDATE, P12-04). | |
| T-BF-4/5/6 | Có phần model: backfill giữ nguyên `EmailConfirmed`, role, `IsActive`, `DeletedAt` (P12-06). | Chưa có Admin bootstrap thật. |
| T-BF-7 | Có: không xóa phiên (P12-06). | |
| T-N-1 | Có: email có khoảng trắng/hoa thường vẫn D17 (P12-01). | |
| T-N-2 | Chưa có: cần so hai email NFC/NFD qua đăng ký. Giới hạn D26 đã ghi. | |
| T-N-3 | Một phần: `NormalizeDisplayName` NFC+trim (P12-01). | Phần API hồ sơ (PUT profile) thuộc P3, chưa triển khai. |
| T-N-4 | Chưa có: endpoint tìm kiếm admin thuộc P4. | Không thêm endpoint sớm. |

### Đối chiếu P1.3 · phiên (mức đã chứng minh)

Ca xUnit P13 nằm trong `tests/identity/P13*Tests.cs`; chạy trên SQLite tạm, host HTTPS thật hoặc service thật. Không phải ca `T-` thiết kế.

| Ca P13 | Minh chứng thật | Ánh xạ `T-S-` |
|---|---|---|
| P13-01 | Register 201 + cookie, login 200 + cookie, me 200; phiên đúng chủ, hạn 8 giờ (±1 phút) | T-S-1 một phần |
| P13-02 | Khách me → 401 `session_invalid`, `application/problem+json`, không Location; GET posts 200 | T-S-1 |
| P13-03 | Xóa dòng phiên sau login → me 401; client độc lập và client còn cookie cũ đều đọc public 200 | T-S-1 |
| P13-04 | TimeProvider cố định: trước hạn hợp lệ; đúng bằng và sau now bị từ chối; không sleep | T-S-1 |
| P13-05 | Thiếu/rỗng session, thiếu/sai kiểu id, sai chủ, không có dòng → từ chối; phiên chủ thật còn nguyên | T-S-1 |
| P13-06 | Khóa (giữ phiên) → me 401, login 401 `invalid_credentials`, không thêm phiên; xóa mềm tương tự | T-S-3, T-S-10, T-S-11 |
| P13-07 | Hai client cùng tài khoản; logout hai lần đều 204 với CSRF mới; client kia me 200; DB còn một phiên | T-S-1, T-S-2 |
| P13-08 | RevokeAll trong giao dịch bên gọi (2 phiên A) + rollback cùng phục hồi; commit rồi mở khóa không sống lại phiên A, phiên B giữ; Start từ chối user khóa | T-A-4 một phần, T-S-3 |
| P13-09 | Trigger lỗi khi insert phiên → 500, không cookie, DB không dòng dở (context khác); bỏ fixture thì login 200 | T-S-1 |
| P13-10 | Me lặp lại không đổi `ExpiresAt` DB (không sliding); login sai không đổi chủ/thu hồi thiết bị; hash null → 401, không phiên | T-S-8 |
| P13-11 | POST logout không CSRF → 400, không ghi; cùng request có CSRF → 204 | – |
| P13-12 | Trigger khóa tài khoản ngay trước khi ghi phiên → login 401 `invalid_credentials`, không cookie, không phiên, toàn giao dịch rollback (kể cả IsActive) | T-S-3 |

Chưa chứng minh ở P1.3: T-S-4 (403 `forbidden` cần role thật, P1.4), T-S-5/T-S-7 (UI), T-S-6 (claim Name = DisplayName, P1.4), T-S-12/T-S-13/T-S-14 (chặn email xác nhận, P2), T-S-15 (admin-login, P3), T-R-9 (admin-login), T-A-1/T-A-6 (hai kết nối Admin cạnh tranh, P4).
Hai client HTTP không chứng minh đồng bộ UI hai tab.

### Đối chiếu P1.4 · principal, Actor, AdminOnly, stats

Ca xUnit P14 nằm trong `tests/identity/P14*Tests.cs`; host dùng hai route **chỉ trong test host** (`/test/actor`, `/test/admin-only`) với middleware, cookie và policy thật, không thêm endpoint vào API.

| Ca P14 | Minh chứng thật | Tầng / giới hạn |
|---|---|---|
| P14-01 | Khách đọc public 200; Actor `(null,null,false)`; Admin resource 401 `session_invalid` | HTTP thật |
| P14-02 | User tên giống Admin: Actor là User, AdminOnly 403 `forbidden`, me 200 | HTTP thật |
| P14-03 | Admin xác nhận trong DB fixture login thật → role Admin, AdminOnly 200 | HTTP thật, không phải admin-login P3 |
| P14-04 | User chưa xác nhận register 201 + phiên; Admin chưa xác nhận không có claim Admin, AdminOnly 403 | HTTP thật |
| P14-05 | Đổi DisplayName trong context khác: request sau thấy tên mới, fallback khi tên là email, hạn DB không tăng, login lại đúng | HTTP thật |
| P14-06 | Hạ role trực tiếp khi phiên còn → mất quyền Admin, me 200; khóa/xóa mềm → 401 | HTTP thật |
| P14-07 | Tạo bài qua API thật: `AuthorId` đúng, `Author` = tên công khai | HTTP thật + DB |
| P14-08 | Stats DB trống 0; 1 User + 1 Admin đủ điều kiện, thêm khóa/xóa/chưa xác nhận → 2; nhiều phiên vẫn 2 | Service thật |
| P14-09 | Tài khoản không mật khẩu được đếm; cancellation ném; DB lỗi ném, không trả 0 | Service thật |
| P14-10 | Regression P11–P13, DTO ba trường, CSRF, hạn 8 giờ, model không đổi | Suite |
| P14-11 | Rehash lỗi: 500, không cookie, không phiên mới, hash cũ giữ (context mới) | HTTP thật + DB |
| P14-12 | Interceptor đếm SQL: validation đúng 1 SELECT; Actor/AdminOnly thêm 0 | Service thật, đo runtime |
| P14-13 | User có claim `User`; Admin chưa xác nhận không có claim Admin; xác nhận email → claim Admin ở request sau | HTTP thật |

T-S-4 và T-S-6 đã đạt ở tầng policy/HTTP thật trong host test (route Admin thật thuộc P4). T-A-1/T-A-6 ở P1.5/P4; T-S-12..14 tại P2; T-S-15/T-R-9 tại P3.

### Danh sách bổ sung ở P1-PREP-R1

Các khoảng T-M-1..3, T-BF-1..7, T-S-8..15, T-N-1..4, T-Q-1..4, T-A-6..8 phản hồi các quyết định D17–D21.

### Đối chiếu P1.5 · transaction quản trị, concurrency, provider

Ca xUnit P15 nằm trong `tests/identity/P15*Tests.cs` (fixture `P15Fixture`, đồng bộ `P15Gate`), dùng SQLite file thật, không EF InMemory.

| Ca P15 | Minh chứng thật | Ánh xạ |
|---|---|---|
| P15-01 | Khóa target: thu hồi 2 phiên target, token chưa dùng bị thu hồi, token UsedAt giữ `RevokedAt` null, token đã thu hồi giữ nguyên, Version +1 đúng một lần, UpdatedAt = now của TimeProvider, phiên người gọi nguyên | T-I06-3, T-I07 |
| P15-02 | Mở khóa không phục hồi phiên; tài khoản/token/phiên khác không bị đụng | T-S-3 |
| P15-03 | Nâng và hạ role đều thu hồi mọi phiên target, giữ token xác minh | T-I07 |
| P15-04 | Xóa mềm giữ email, `DeletedAt` set, `IsActive=false`, thu hồi phiên+token, `Posts.AuthorId` giữ; không mở khóa lại được | T-G05, T-I06 |
| P15-05 | No-op không tăng Version/đổi UpdatedAt/thu hồi; Version cũ vẫn bị `StaleVersion` kiểm trước no-op | T-A-3 |
| P15-06 | Tự khóa/tự hạ quyền/tự xóa → `SelfAction`, không side effect | T-A-2 |
| P15-07 | Version lệch → `StaleVersion`, không đổi DB | T-A-3 |
| P15-08 | Người gọi có phiên nhưng không phải Admin → `Forbidden`, giữ phiên | T-S-4 |
| P15-09 | Phiên người gọi bị thu hồi trước transaction → `SessionInvalid` | T-S-3 |
| P15-10 | Hủy trước commit → `OperationCanceledException`, rollback, không ghi dở | – |
| P15-11 | T-A-1 hai chiều: hai Admin khóa nhau trên hai scope/connection cùng DB, có barrier tất định; một thao tác thành công, thao tác sau `SessionInvalid`, còn đúng 1 Admin hiệu lực, phiên người thắng nguyên | T-A-1 |
| P15-12 | T-A-6: hai Admin sửa cùng target Version 1 → một thành công, một `StaleVersion`, Version cuối 2 | T-A-6 |
| P15-13 | T-A-5: chỉ 1 Admin hiệu lực (bỏ qua Admin khóa/chưa xác nhận/xóa mềm) → `LastAdmin` ưu tiên hơn `SelfAction`, không đổi dữ liệu | T-A-5 |
| P15-14 | T-A-4: trigger chặn DELETE phiên sau UPDATE Users đã gửi → rollback user (IsActive, Version, UpdatedAt), phiên, token | T-A-4 |
| P15-15 | T-A-4 chuỗi: trigger chặn UPDATE token sau khi phiên đã thu hồi → rollback cả phiên | T-A-4 |
| P15-16 | T-A-7: writer độc lập giữ `BEGIN IMMEDIATE`; đo Stopwatch ≈ 3 attempt × 2s + backoff, `DatabaseBusy`, không ghi dở; nhả lock thì thao tác mới thành công | T-A-7 |
| P15-17 | T-A-8: `SELECT sqlite_version()` runtime thật (3.53.3); reader đọc dở → `DROP TABLE` trả `SQLITE_LOCKED` (6); đóng reader → thành công. Kèm chứng minh application không retry LOCKED (1 lượt thử) | T-A-8, D25 |
| P15-18 | BUSY hai lần rồi thành công: đúng 3 lượt thử | T-A-7 |
| P15-19 | BUSY mãi: đúng 3 lượt thử rồi `DatabaseBusy` | T-A-7 |
| P15-20 | Work chạy trong transaction của helper (BEGIN IMMEDIATE đã giữ lock: writer khác nhận BUSY); rollback+dispose nhả lock ngay | – |

### P1.5-R1 · bằng chứng bổ sung (`P15ReviewTests`)

| Ca P15 | Minh chứng thật | Ánh xạ |
|---|---|---|
| P15-21 | Cancellation trước khi bắt đầu: `OperationCanceledException`, không ghi DB, không đổi phiên/token | R1-02 A |
| P15-22 | Cancellation trong backoff: attempt 1 nhận BUSY (dấu hiệu log), hủy ngay → không có attempt 2, `OperationCanceledException` | R1-02 B |
| P15-23 | Cancellation sau khi `UPDATE "Users"` đã gửi tới SQLite (gate xác nhận) trước commit → rollback toàn bộ: IsActive, RoleId, Version, UpdatedAt, phiên, token giữ nguyên | R1-02 C |
| P15-24 | Revalidation sau retry: writer giữ lock, operation B nhận BUSY và trong backoff writer thu hồi phiên B rồi commit → attempt 2 (scope mới) đọc lại caller → `SessionInvalid`, target không đổi; 2 attempt | R1-03 |
| P15-25 | Lỗi DB mã 1 không bị map thành DatabaseBusy | R1-04 |
| P15-26 | LOCKED đi qua service → `DatabaseLocked`; fixture sạch sau đó vẫn chạy bình thường | R1-04 |
| P15-27 | Role `Premium`/`admin`/rỗng/khoảng trắng/null → `InvalidRole`, không đổi RoleId/Version/phiên/token, không tạo role | R1-05 |
| P15-28 | Role lạ đã có trong DB (`Moderator`) vẫn bị từ chối | R1-05 |
| P15-29 | user_id không khớp chủ phiên hoặc phiên hết hạn → `SessionInvalid`, target nguyên | R1-05 |
| P15-30 | `DefaultTimeout` = 2s trong lượt thử và được khôi phục (connection khác vẫn 30s) | R1-04 |
| P15-31 | T-A-7 lặp 3 lượt: `sqlite_version` runtime, 3 attempt/lượt, elapsed mỗi lượt in ra (đo được ~6.5s/lượt) | R1-04 |

Giới hạn R1: P15-24 chứng minh thứ tự BUSY → thay đổi/commit của writer → attempt 2 bằng log và write lock thật, không sleep. Không có ca nào chứng minh hành vi khi commit native SQLite bị lỗi giữa commit (được xử lý ở source: `WriteCommitException`, không retry).

P1.5 FV: P15-23 được siết lại để chờ `UPDATE "Users"` **hoàn tất** (gate chặn lệnh kế tiếp `DELETE FROM "AuthSessions"`), tức là chứng minh trường hợp "UPDATE thực sự hoàn thành trong transaction, trước commit", không chỉ "đã gửi". Cleanup failure (`WriteCleanupException`) và nhánh `AsyncServiceScope.DisposeAsync` lỗi chỉ có bằng chứng source; chưa có test runtime vì khó tái hiện tất định.

Giới hạn: P15-11/P15-12 dùng TCS để dựng interleaving đã kiểm soát, không chứng minh mọi thứ tự có thể. P15-16 đo thời gian thực nhưng khoảng chấp nhận rộng (5–12s) để không flaky trên máy chậm.

### Đối chiếu P1.6 · CHECK, schema inventory, UTC, role whitelist

P16SchemaTests.cs kiểm SQLite file tạm dùng EnsureCreated từ EF model.

| Ca P16 | Minh chứng thật |
|---|---|
| P16-01 | 5 bảng Identity, 35 cột, đếm được 21 CHECK trong DDL thực tế |
| P16-02 | Roles: Code rỗng/quá 20, IsSystem ngoài 0/1, NULL; seed (1,User),(2,Admin); Code unique; Description biên |
| P16-03 | Users: Email rỗng/255, NormalizedEmail rỗng, DisplayName <2/>80, BirthYear 1899, Address 256, PhoneNumber 21 đều bị từ chối đúng constraint; NULL optional và biên đúng hợp lệ |
| P16-04 | IsActive/EmailConfirmed ngoài 0/1, Version 0/1.5, UpdatedAt < CreatedAt bị từ chối; UpdatedAt = CreatedAt hợp lệ |
| P16-05 | AuthSessions: Id rỗng/33 bị từ chối; PK unique; FK; index UserId/ExpiresAt; cascade khi xóa User |
| P16-06 | ExternalLogins: Provider rỗng, Subject rỗng; unique (Provider,Subject) và (UserId,Provider); FK cascade |
| P16-07 | EmailVerifications: TokenHash rỗng, ExpiresAt = CreatedAt, UsedAt ngoài khoảng, UsedAt = ExpiresAt, RevokedAt < CreatedAt, UsedAt + RevokedAt cùng lúc; biên hợp lệ (UsedAt = CreatedAt, UsedAt = ExpiresAt − 1 tick, RevokedAt = CreatedAt, cả hai NULL) |
| P16-08 | Trạng thái token đã dùng / đã thu hồi không đồng thời; token hết hạn vẫn bị CK-V03 |
| P16-09 | `ResolvedRole`: User→User, Admin+confirmed→Admin, Admin+unconfirmed→null, User+unconfirmed→User, Moderator/Premium/admin/ADMIN/""/null→null; role Moderator trong fixture không nhận claim và không có quyền Admin qua principal |
| P16-10 | Round-trip UTC: CreatedAt/UpdatedAt/ExpiresAt/UsedAt trả lại Kind=Utc và đúng giá trị (gồm tick lẻ); DeletedAt/RevokedAt NULL; lưu dạng text ISO sortable `yyyy-MM-dd HH:mm:ss[.fffffff]` (độ chính xác phần lẻ do provider quyết định, quan sát thực tế 7 chữ số) |
| P16-11 | Default RoleId=1, IsActive=1, EmailConfirmed=0, Version=1, PasswordHash NULL; NormalizedEmail unique; FK Role RESTRICT; index NormalizedEmail/RoleId |
| P16-12 | Backfill idempotent: lần 1 sửa 1 dòng, lần 2 = 0; SearchText đúng; Version/UpdatedAt không đổi |
| P16-14 | So sánh CHECK trên Users của EnsureCreated với mã migration F0 lịch sử, khi PasswordHash còn NOT NULL. Không kiểm snapshot hiện hành. |

P16-13 (regression P1.3/P1.4/P1.5) chạy lại toàn bộ P11–P15 trong TRX đầy đủ.

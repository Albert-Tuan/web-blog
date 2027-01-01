# Ghi chú cho migration S5 (`DevDiaryV12`)

Ngày 31/12/2026 đã ghép thử `feature/services` với PR #11 của TV2 (commit `08a637e`) trong thư mục tạm. Migration chưa đưa vào repo vì spec yêu cầu sinh một lần trên code đã ghép chính thức.

**Kết luận: không dùng nguyên migration EF tự sinh.** Database trống chạy được, nhưng database cũ có bài viết hoặc tài khoản thì lỗi.

## Khi ghép code

- `WebBlog.Api.csproj`: giữ cả `MailKit` (TV3) và `HtmlSanitizer` (TV2).
- Sau PR #16, PR #11 còn xung đột ở `Header.jsx` và `ListToolbar.jsx`; TV2 xử lý.
- Test Identity tạo `Post` có `Tags` không còn build được, TV1 cần sửa: `P11AccountStateTests`, `P12PreservationTests`, `P15TransactionTests`. Sau đó còn trượt `P12_06` (đọc cột `Tags`) và `P14_07` (đăng bài).
- Test Blog đặt đồng hồ giả cố định ngày 30/12/2026 (`BlogHost.DefaultUtc`), nên từ ngày 31/12 cookie bị coi là hết hạn và 5 ca trượt. TV2 cần đổi sang ngày xa hơn hoặc giờ hiện tại.

## Sửa `DevDiaryV12` sau khi sinh

```powershell
dotnet ef migrations add DevDiaryV12 --project backend/WebBlog.Api
```

1. Đầu hàm `Up`, cất thẻ cũ để `BlogModule.BackfillAsync` chuyển sang `Tags`/`PostTags`:

```csharp
migrationBuilder.Sql("""
    CREATE TABLE "__LegacyPostTags" ("PostId" INTEGER NOT NULL PRIMARY KEY, "TagsJson" TEXT NOT NULL);
    INSERT INTO "__LegacyPostTags" ("PostId", "TagsJson") SELECT "Id", "Tags" FROM "Posts";
    """);
```

2. EF đoán nhầm là đổi tên cột `Tags` thành `UpdatedAt`. Thay `RenameColumn` đó bằng `DropColumn` cột `Tags` và `AddColumn<DateTime>` cột `UpdatedAt` (`nullable: false`).
3. Cột `Status` của `Posts`: đổi `defaultValue: ""` thành `"Published"`, nếu không sẽ vi phạm `CK_Posts_Status_Enum`.
4. Xóa 8 lệnh `UpdateData` của `Posts` (ghi đè bài mẫu đã sửa), và `InsertData` của `Tags`, `PostTags` (trùng với phần backfill). Giữ `InsertData` của `Categories` và `PremiumPlans`.
5. Trước lệnh `CreateIndex` đầu tiên:

```csharp
migrationBuilder.Sql("""UPDATE "Posts" SET "UpdatedAt" = "PublishedAt";""");
```

## Migration P5 của TV1

PR #16 đã sửa lỗi tên hiển thị rỗng của tài khoản cũ. QA-02 (`SearchText` phải rỗng trước backfill) được sửa trên nhánh `fix/qa-02-searchtext`. EF không chạy lại migration đã có trong lịch sử: database trên máy cá nhân đã chạy P5 cũ chỉ cần chạy `--task backfill`.

QA-04: backfill Blog của TV2 đổi tác giả là email thành `Thành viên {id}`. Yêu cầu mới là ưu tiên tên công khai của tài khoản, nên TV2 cần chỉnh `BlogBackfill.BackfillPostsAsync`.

## Kết quả thử

Thử ngày 31/12/2026, trước PR #16; khi làm S5 phải chạy lại trên code mới.

| Kiểm tra | Database trống | Database cũ (có tài khoản, bài tự viết, bài mẫu đã sửa) |
|---|---|---|
| `migrate`, `backfill`, rồi chạy lại cả hai | Đạt, lần hai không đổi dữ liệu | Đạt, lần hai không đổi dữ liệu |
| Số bảng, `integrity_check`, `foreign_key_check` | 14, ok, không lỗi | 14, ok, không lỗi |
| Bài, thẻ, liên kết | 8, 21, 24 | Đủ 9 bài, bài đã sửa giữ nguyên, thẻ trùng được gộp |
| Tài khoản cũ | – | Giữ Id và mật khẩu, tác giả không còn lộ email, phiên cũ bị thu hồi |

## Dọn bảng tạm

Chỉ chạy khi đã sao lưu, `backfill` thành công và đã đối chiếu thẻ, trước khi mở web:

```bash
docker run --rm -v devdiary_data:/data alpine \
  sh -c 'apk add -q sqlite && sqlite3 /data/db/devdiary.db "DROP TABLE __LegacyPostTags;"'
```

Sau đó chạy lại `backfill` một lần để chắc chắn không có gì thay đổi.

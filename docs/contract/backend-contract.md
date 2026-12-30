# Hợp đồng backend

Trạng thái: **contract đã quy định**; implementation bên dưới là **đã có** nếu ghi rõ file, ngược lại là **chưa có**.

## Namespace và vị trí

| Khai báo | Namespace | Vị trí |
|---|---|---|
| `Actor`, `ICurrentActor`, `IPremiumReader`, `IIdentityStats`, `IBlogStats`, `PageResult<T>`, `SearchKey` | `WebBlog.Api.Shared` | `backend/WebBlog.Api/Shared/` (TV1 sở hữu) |
| `IdentityModule` | `WebBlog.Api.Modules.Identity` | `backend/WebBlog.Api/Modules/Identity/` (TV1) |
| `BlogModule` | `WebBlog.Api.Modules.Blog` | `backend/WebBlog.Api/Modules/Blog/` (TV2) |
| `ServicesModule` | `WebBlog.Api.Modules.Services` | `backend/WebBlog.Api/Modules/Services/` (TV3) |

Kiểu khóa user/bài là `int`, thời gian là `DateTime` UTC, truyền `CancellationToken` từ request.

## Chữ ký đã quy định

```csharp
public sealed record Actor(int? Id, string? DisplayName, bool IsAdmin);
public interface ICurrentActor { Actor Value { get; } }
public interface IPremiumReader {
    Task<DateTime?> ActiveUntilAsync(int userId, DateTime nowUtc, CancellationToken ct);
}
public interface IIdentityStats { Task<int> ActiveUsersAsync(CancellationToken ct); }
public interface IBlogStats { Task<int> PublishedPostsAsync(CancellationToken ct); }
public sealed record PageResult<T>(IReadOnlyList<T> Items, int Page,
    int PageSize, int TotalItems, int TotalPages);
public static string SearchKey.From(string input);
```

### Actor

- Khách luôn là `(null, null, false)`. Đã có test.
- `IsAdmin` chỉ dựa trên role đã xác minh của tài khoản đang hoạt động. Không dựa vào email, form, header hay cache.
- `DisplayName` là tên công khai. Không dùng email làm tên tác giả.
- F0 (schema cũ chưa có role/DisplayName): tên trung tính `Thành viên {id}` và quyền User.

### SearchKey

Quy ước chốt (Technical Leader, P0-R2):

```
NFC → Trim → ToUpperInvariant → NFC
```

- Bước NFC đầu gộp dấu tổ hợp; bước NFC cuối đảm bảo kết quả dựng sẵn vì `ToUpperInvariant` có thể trả dạng tổ hợp.
- Không bỏ dấu tiếng Việt.
- Idempotent: `From(From(x)) == From(x)`.
- Dùng đúng hàm này cả lúc ghi lẫn lúc tìm (cả trong `Where` nếu EF dịch được). Không dựa vào `NOCASE` của SQLite.

## Module hooks

```csharp
public static void IdentityModule.Add(WebApplicationBuilder builder);
public static void IdentityModule.Map(WebApplication app);
public static void BlogModule.Add(WebApplicationBuilder builder);
public static void BlogModule.Map(WebApplication app);
public static void ServicesModule.Add(WebApplicationBuilder builder);
public static void ServicesModule.Map(WebApplication app);
public static void ServicesModule.ConfigurePipeline(WebApplication app);
```

Thứ tự trong `Program.cs`:

1. Cấu hình có sẵn của app (controllers, antiforgery, authentication, authorization, rate limiter, DbContext, CORS).
2. `IdentityModule.Add`, `BlogModule.Add`, `ServicesModule.Add` trước `builder.Build()`.
3. Sau Build, theo đúng thứ tự: exception handler → status code pages → `ServicesModule.ConfigurePipeline(app)` (proxy tin cậy, khi TV3 có hook) → HTTPS redirection (bọc `!IsDevelopment`) → CORS → Authentication → Authorization → RateLimiter → `MapControllers` một lần.
4. `IdentityModule.Map`, `BlogModule.Map`, `ServicesModule.Map` sau middleware.
5. Xử lý `--task`, sau đó `Run`.

**Trạng thái đang chạy (`186a9f9`)**: chưa có `ServicesModule.ConfigurePipeline`; `Program.cs` đang là exception handler → status code pages → HTTPS (khi không Development) → CORS → Authentication → Authorization → RateLimiter → `MapControllers` → `IdentityModule.Map` → CLI. Thứ tự trên là đích khi ghép, không phải mô tả hiện trạng.

### Health endpoint (TV3)

`GET /api/health/live` trả 200 khi tiến trình còn chạy. `GET /api/health/ready` trả 200 khi đủ điều kiện (DB kết nối được) và **503** khi chưa sẵn sàng. TV1 không sở hữu endpoint này, chỉ ghi để kiểm tra khi ghép.

Không đăng ký trùng authentication, authorization, CORS hay middleware.

### ConfigurePipeline

TV3 cung cấp để xử lý proxy tin cậy (forwarded headers). TV1 gọi trước HTTPS redirection. Ở F0 chưa có hook nên lời gọi chưa được đặt vào `Program.cs`.

## EF configuration discovery

`BlogDbContext.OnModelCreating` kết thúc bằng đúng một lần:

```csharp
modelBuilder.ApplyConfigurationsFromAssembly(typeof(BlogDbContext).Assembly);
```

Mỗi chủ tạo `IEntityTypeConfiguration<T>` trong module của mình và dùng `db.Set<T>()` cho bảng mới. Không lặp cấu hình cũ. Không đưa model EF ra response.

Ở F0 chưa có class `IEntityTypeConfiguration` nào, nên EF in cảnh báo "No instantiatable types implementing IEntityTypeConfiguration" và `has-pending-model-changes` vẫn báo không đổi schema.

## Backfill

```csharp
public static Task IdentityModule.BackfillAsync(IServiceProvider services, CancellationToken ct);
public static Task BlogModule.BackfillAsync(IServiceProvider services, CancellationToken ct);
```

- `IdentityModule.BackfillAsync` ở P1.2 đã làm thật (chuẩn hóa `SearchText` theo lô, xem [migration-handoff.md](identity/migration-handoff.md)); trước P1.2 là no-op.
- `BootstrapAdminAsync` chưa cài: phải ném lỗi và CLI trả mã khác 0. Đã có.
- Backfill của Blog do TV2 cung cấp. Khi hoàn chỉnh, backfill không được hạ quyền, xóa xác nhận hay thu hồi phiên sai.

## CLI `--task`

Xử lý trong `Program` sau Build, trước Run, trong một scope:

| Task | Hành vi F0 | Khi ghép (P0.4) | Exit code |
|---|---|---|---|
| `migrate` | `Database.MigrateAsync()` | Giữ nguyên | 0 thành công, 1 lỗi |
| `backfill` | Chỉ `IdentityModule.BackfillAsync` (no-op) | `IdentityModule.BackfillAsync` rồi `BlogModule.BackfillAsync`, cùng một scope | 0 thành công, 1 lỗi |
| `bootstrap-admin` | Chưa cài, ném `NotSupportedException` | Chưa cài ở F0; P2 cài `IdentityModule.BootstrapAdminAsync` | 1 |
| Task khác / thiếu tên | Không hỗ trợ | Giữ nguyên | 2 |
| Task khác / thiếu tên | Không hỗ trợ | 2 |

Không khởi động web server khi chạy task. Không đưa mật khẩu vào argv; khi cài bootstrap dùng stdin kín.

## Policy

`AdminOnly` (tên hằng `IdentityModule.AdminOnlyPolicy`) yêu cầu đã xác thực và thỏa `AdminRequirement`. Handler chỉ đọc `ICurrentActor`.

## Quy ước khác

- Cookie: `WebBlog.Auth` (HttpOnly, SameSite Strict, 8 giờ, không sliding), `WebBlog.Csrf`.
- CSRF: header `X-CSRF-TOKEN` cho POST/PUT/DELETE qua `ValidateCsrfFilter`.
- CORS: chỉ `GET/POST/PUT/DELETE` (không PATCH) và `AllowCredentials`.
- Lỗi: ProblemDetails `{status, title, code?, errors?}`.
- Không đặt Premium trong `GET /api/auth/me`; dùng `GET /api/me/premium` của TV3.

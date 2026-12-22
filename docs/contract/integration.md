# Tích hợp F0

Mốc gốc: `f19da537ec833a68776edf08795bffbb4b777bb3`. Mốc hợp đồng: `912b2c54cbb60306ebd1c5e85c583a161e42ed36` (merge PR #2). Mốc nghiệm thu F0 chưa xác nhận; xem [baseline.md](baseline.md).

## Trạng thái từng hạng mục

| Hạng mục | Chủ | Contract | Implementation | Ghi chú |
|---|---|---|---|---|
| `Shared/Actor`, `ICurrentActor`, `IPremiumReader`, `IIdentityStats`, `IBlogStats`, `PageResult`, `SearchKey` | TV1 | Có | **Đã có** | `backend/WebBlog.Api/Shared/` |
| `IdentityModule.Add/Map`, `BackfillAsync`, `BootstrapAdminAsync` | TV1 | Có | **Đã có** (F0) | Bootstrap ném lỗi có chủ đích |
| `ICurrentActor` dựng từ principal | TV1 | Có | **Đã có** | F0: tên trung tính, role User |
| `IIdentityStats` | TV1 | Có | **Đã có** (trả 0 tại F0) | P1 thay bằng truy vấn thật |
| Policy `AdminOnly` + handler | TV1 | Có | **Đã có** | Từ chối mọi người khi chưa có role trong DB |
| `TimeProvider.System` | TV1 | Có | **Đã có** | Đăng ký một lần trong `IdentityModule.Add` |
| `ApplyConfigurationsFromAssembly` | TV1 | Có | **Đã có** | `BlogDbContext.OnModelCreating` |
| CLI `--task` | TV1 | Có | **Đã có** | `migrate`, `backfill`, `bootstrap-admin` (lỗi), task lạ mã 2 |
| `src/features/identity/routes.jsx` | TV1 | Có | **Đã có** | Chưa được TV2 render |
| `RequireAuth` nhận `admin` | TV1 | Có | **Đã có** | Baseline đã có member guard |
| `apiError` dùng chung | TV1 | Có | **Đã có** | Giữ interceptor CSRF và 401 event |
| `BlogModule.Add/Map/BackfillAsync`, `IBlogStats` | TV2 | Có | **Chưa có** | Chưa gọi trong `Program.cs` |
| Route collector trong `App.jsx`, `src/shared/index.js` | TV2 | Có | **Chưa có** | Manifest TV1 chưa được dùng |
| `ServicesModule.Add/Map/ConfigurePipeline`, `IPremiumReader` | TV3 | Có | **Chưa có** | Chưa gọi trong `Program.cs` |
| Health endpoint | TV3 | `GET /api/health/live`, `GET /api/health/ready` | **Chưa có** | `live` 200 khi chạy; `ready` 200 khi đủ điều kiện, **503** khi chưa sẵn sàng |
| Google handler, MailKit, cấu hình `appsettings` | TV3 | Có (mục I4) | **Chưa có** | P2/P5 |

## Lời gọi cần ghép khi hook có mặt

Trong `backend/WebBlog.Api/Program.cs`, ba vị trí khác nhau (không chạy liền nhau):

```csharp
// 1. Trước builder.Build(): đăng ký dịch vụ của module
BlogModule.Add(builder);
ServicesModule.Add(builder);

// 2. Ngay sau builder.Build(), trước UseHttpsRedirection: proxy tin cậy
ServicesModule.ConfigurePipeline(app);

// 3. Sau Authentication/Authorization/RateLimiter và MapControllers: endpoint của module
BlogModule.Map(app);
ServicesModule.Map(app);
```

`--task backfill` khi ghép gọi Identity rồi Blog (xem [backend-contract.md](backend-contract.md#cli---task)).

## Cách kiểm tra lại sau khi ghép

1. `dotnet build backend/WebBlog.Api`
2. `dotnet test tests/identity/Module.Tests.csproj`
3. `python3 scripts/smoke-api.py`
4. `python3 tests/identity/http_checks.py`
5. `npx playwright test --config tests/identity/ui/playwright.config.js`
6. `npm run test:browser` (smoke chung, TV3 sở hữu `scripts/smoke-browser.mjs`; hiện còn issue đã biết)

## Bằng chứng F0 hiện tại

Các dòng dưới là kết quả TV1-FIX trên `fix/tv1-f0-contract` (`a1fa33a`), trước PR #3; chưa có log chạy lại trên merge commit `186a9f9` nên không khẳng định lại cho SHA đó.

- `dotnet build`: 0 warning, 0 error.
- `dotnet test tests/identity/Module.Tests.csproj`: 19/19 ca qua, chạy 3 lần liên tiếp.
- `dotnet ef migrations has-pending-model-changes`: không đổi schema.
- `scripts/smoke-api.py`: PASS 92 HTTP checks.
- `tests/identity/http_checks.py`: PASS 12 checks.
- `npx playwright test --config tests/identity/ui/playwright.config.js`: 10/10 ca qua.
- `npm run test:browser`: FAIL đã biết, thuộc `scripts/smoke-browser.mjs` của TV3.

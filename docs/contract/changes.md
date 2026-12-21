# Nhật ký thay đổi hợp đồng

Mọi thay đổi thêm field tùy chọn, đổi status code, đổi chữ ký đều ghi ở đây. TV1 là chủ file; chủ module liên quan phải đồng ý trước.

## TV1-FIX (21/12/2026) · sau PR #2

Không đổi chữ ký hay API. Chỉ sửa tài liệu và test:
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

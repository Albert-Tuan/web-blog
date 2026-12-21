# Nhật ký thay đổi hợp đồng

Mọi thay đổi thêm field tùy chọn, đổi status code, đổi chữ ký đều ghi ở đây. TV1 là chủ file; chủ module liên quan phải đồng ý trước.

## P0-R2 (21/12/2026)

- **SearchKey:** chốt thứ tự `NFC → Trim → ToUpperInvariant → NFC` (trước đó: `Trim → ToUpperInvariant → NFC`). Không đổi chữ ký. Lý do: bước NFC đầu gộp dấu tổ hợp trước khi so sánh, bước cuối đảm bảo kết quả dựng sẵn.
- Bổ sung tài liệu `docs/contract/` (README, backend-contract, frontend-contract, integration, changes).

## P0-R1 (21/12/2026)

- Phục hồi baseline sang `f19da53`. Không đổi API contract.
- `apiError` chuyển sang thông báo chung theo ProblemDetails.
- `RequireAuth` thêm tham số `admin` (mặc định `false`), giữ tương thích lời gọi cũ.

## P0 (21/12/2026)

- Tạo các contract dùng chung đầu tiên trong `WebBlog.Api.Shared`.

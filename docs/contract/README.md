# Hợp đồng chung DevDiary 1.0

Tài liệu do TV1 sở hữu trong `docs/contract/`. Mọi thay đổi hợp đồng đi qua đây sau khi chủ liên quan đồng ý (mục 7.5 của quy ước chung).

## Mục lục

| Tệp | Nội dung |
|---|---|
| [backend-contract.md](backend-contract.md) | Namespace, interface C#, Actor, PageResult, SearchKey, module Add/Map, ConfigurePipeline, EF discovery, backfill |
| [frontend-contract.md](frontend-contract.md) | Route manifest, `useAuth`, `RequireAuth`, thông báo lỗi HTTP, quy ước query danh sách |
| [integration.md](integration.md) | Ai nối gì trong F0, phụ thuộc TV2/TV3, cách kiểm tra lại |
| [changes.md](changes.md) | Nhật ký thay đổi hợp đồng |
| [baseline.md](baseline.md) | SHA F0 đã kiểm chứng (chưa ghi khi nhóm chưa tích hợp xong) |

## Trạng thái ở thời điểm hiện tại

Đây là F0 trên baseline `f19da53`. Hợp đồng đã quy định đầy đủ, nhưng implementation mới có phần của TV1. Bảng trạng thái nằm trong [integration.md](integration.md).

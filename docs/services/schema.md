# Services · Schema

TV3 sinh migration một lần ở S5 sau khi ghép model của cả ba module. Tài liệu này mô tả phần Services để đối chiếu lúc đó.

## Contacts (S1)

Khai báo tại `Modules/Services/Data/ContactConfiguration.cs`. Bảng mới, không có dữ liệu cũ cần chuyển, không có FK tới Users.

| Cột | Kiểu SQLite | Null | Mặc định | Ràng buộc |
|---|---|---|---|---|
| Id | INTEGER | Không | Tự tăng | PK |
| Name | TEXT | Không | – | 2–80 ký tự |
| Email | TEXT | Không | – | 1–254 ký tự |
| Subject | TEXT | Không | – | 3–150 ký tự |
| Message | TEXT | Không | – | 10–3000 ký tự |
| SearchText | TEXT | Không | – | Tên, email, chủ đề, nội dung qua `SearchKey.From` (giữ dấu) |
| Status | TEXT | Không | `New` | `New`, `Read`, `Resolved` |
| CreatedAt | TEXT | Không | – | UTC |
| UpdatedAt | TEXT | Không | – | UTC, `UpdatedAt >= CreatedAt` |
| Version | INTEGER | Không | 1 | Số nguyên ≥ 1, concurrency token |

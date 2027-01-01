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

## PremiumPlans, Payments, Subscriptions (S2–S3)

Khai báo tại `Modules/Services/Data/PaymentConfiguration.cs`. Cả ba là bảng mới.

| Bảng | Cột | Khóa và ràng buộc |
|---|---|---|
| PremiumPlans | Id, Code, Name, PriceVnd, DurationDays, IsActive (mặc định 1) | UQ Code. PriceVnd ≥ 0, DurationDays > 0. HasData: `DD30`, 29.000đ, 30 ngày |
| Payments | Id, OrderRef, UserId, PlanId, ClientRequestId, AmountVnd, DurationDays, Provider, ProviderTxnId?, Status, CreatedAt, PaidAt?, UpdatedAt, Version | UQ OrderRef; UQ (UserId, ClientRequestId); `UX_Payments_Success` duy nhất (Provider, ProviderTxnId) khi Paid; FK Users và PremiumPlans RESTRICT; Status `Pending`/`Paid`/`Failed`; Paid khi và chỉ khi có PaidAt |
| Subscriptions | Id, PaymentId, StartsAt, EndsAt | UQ và FK PaymentId RESTRICT; EndsAt > StartsAt. Không có UserId: chủ kỳ là `Payments.UserId` |

`StartsAt`/`EndsAt` lưu TEXT `yyyy-MM-dd HH:mm:ss.fffffff` (UTC, đủ 7 số lẻ) để SQLite so sánh chuỗi đúng thứ tự thời gian.

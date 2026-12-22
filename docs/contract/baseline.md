# Baseline

Ba mốc khác nhau, không được lẫn:

| Mốc | Giá trị | Ý nghĩa |
|---|---|---|
| Mốc gốc | `f19da537ec833a68776edf08795bffbb4b777bb3` | Baseline ban đầu cả nhóm cùng dựng trên |
| Mốc hợp đồng | `912b2c54cbb60306ebd1c5e85c583a161e42ed36` | Merge PR #2 (nền Identity của TV1) vào `foundation/devdiary-v1`; TV2/TV3 đối chiếu HEAD của mình chứa mốc này |
| Mốc nghiệm thu F0 | **chưa xác nhận** | Do nhóm công bố sau khi ghép đủ ba module và qua kiểm tra trên develop |

Chưa có SHA F0 hoàn chỉnh được ghi nhận.

Lý do: F0 của nhóm phải ghép đủ ba module (TV1, TV2, TV3) và qua kiểm tra thì mới có SHA tích hợp. Không dùng HEAD chưa commit của bất kỳ nhánh nào làm SHA tích hợp, và không lấy mốc hợp đồng thay cho mốc nghiệm thu.

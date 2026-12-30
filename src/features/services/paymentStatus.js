export const PAYMENT_LABELS = { Pending: 'Chờ xác nhận', Paid: 'Đã thanh toán', Failed: 'Thất bại' };

export const PAYMENT_FILTERS = [
  { key: 'status', label: 'Trạng thái', options: Object.entries(PAYMENT_LABELS).map(([value, label]) => ({ value, label })) },
];

export const PAYMENT_SORTS = [
  { value: 'createdAt|desc', label: 'Mới nhất trước' },
  { value: 'createdAt|asc', label: 'Cũ nhất trước' },
  { value: 'amountVnd|asc', label: 'Số tiền tăng dần' },
  { value: 'amountVnd|desc', label: 'Số tiền giảm dần' },
  { value: 'status|asc', label: 'Theo trạng thái A–Z' },
  { value: 'status|desc', label: 'Theo trạng thái Z–A' },
];

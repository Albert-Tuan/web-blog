export const STATUS_LABELS = { New: 'Mới', Read: 'Đã đọc', Resolved: 'Đã xử lý' };

// Trạng thái có thể chuyển tới, khớp với ContactStatus.CanChange ở backend.
export const NEXT_STATUSES = { New: ['Read', 'Resolved'], Read: ['Resolved'], Resolved: [] };

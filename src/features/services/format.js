export const formatDate = value => (value ? new Date(value).toLocaleString('vi-VN') : '—');
export const formatVnd = value => `${value.toLocaleString('vi-VN')}đ`;

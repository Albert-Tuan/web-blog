// Sau callback Google, điều hướng toàn trang để AuthProvider mount lại và lấy /auth/me
// từ server (không dùng cache localStorage cũ khi trạng thái tài khoản vừa thay đổi).
// Giữ nguyên returnUrl hợp lệ (chỉ path nội bộ bắt đầu bằng '/').
export default function GoogleCallbackBridge() {
  const params = new URLSearchParams(window.location.search);
  const raw = params.get('returnUrl');
  const safe = raw && raw.startsWith('/') && !raw.startsWith('//') && !raw.includes('\\') ? raw : '/account';
  window.location.replace(safe);
  return null;
}

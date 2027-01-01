import { useEffect, useRef } from 'react';
import { useLocation, useNavigate } from 'react-router-dom';
import { useAuth } from '../../auth/AuthContext';

// Bảng mã lỗi công khai do /api/auth/google/complete trả về. Không hiển thị raw query,
// exception hay dữ liệu định danh của provider.
const ERROR_MESSAGES = {
  cancelled: 'Đã hủy đăng nhập Google.',
  provider_error: 'Google chưa hoàn tất xác thực. Vui lòng thử lại.',
  invalid_state: 'Phiên xác thực Google không hợp lệ. Vui lòng thử lại.',
  proof_missing: 'Phiên xác minh Google đã hết hạn hoặc không hợp lệ. Vui lòng thử lại.',
  proof_expired: 'Phiên xác minh Google đã hết hạn. Vui lòng thử lại.',
  subject_mismatch: 'Tài khoản Google không khớp với liên kết hiện tại.',
  email_unverified: 'Email Google chưa được xác minh.',
  email_unconfirmed: 'Email chưa được xác nhận. Vui lòng kiểm tra hộp thư.',
  email_conflict: 'Email này đã được đăng ký bằng mật khẩu. Vui lòng đăng nhập bằng mật khẩu.',
  account_unavailable: 'Tài khoản hiện không thể đăng nhập.',
  admin_required: 'Tài khoản này không có quyền quản trị.',
  link_failed: 'Không thể liên kết Google. Vui lòng thử lại.',
  subject_taken: 'Tài khoản Google này đã được liên kết ở nơi khác.',
  not_linked: 'Tài khoản chưa liên kết với Google.',
  email_mismatch: 'Email Google không khớp với tài khoản đang liên kết.',
  already_linked: 'Tài khoản đã liên kết với Google.',
  last_login_method: 'Không thể gỡ phương thức đăng nhập cuối cùng.',
  password_exists: 'Tài khoản đã có mật khẩu.',
};

function safeReturnUrl(raw) {
  return typeof raw === 'string' && raw.startsWith('/') && !raw.startsWith('//')
    && !raw.includes('\\') && !/^\/(auth\/complete|login|register|admin\/login)([/?#]|$)/.test(raw)
    ? raw : '/account';
}

// Side effect chạy đúng một lần sau mount (kể cả StrictMode) nhờ ref cố định, không chạy trong render.
export default function GoogleCallbackBridge() {
  const location = useLocation();
  const navigate = useNavigate();
  const { refresh } = useAuth();
  const handled = useRef(false);

  useEffect(() => {
    // StrictMode mount lại effect trong dev: chỉ xử lý callback một lần cho cùng search.
    if (handled.current) return;
    handled.current = true;
    const params = new URLSearchParams(location.search);
    const error = params.get('error');
    const linked = params.get('linked');
    const destination = safeReturnUrl(params.get('returnUrl'));

    if (error) {
      const message = ERROR_MESSAGES[error] || 'Không thể hoàn tất đăng nhập Google. Vui lòng thử lại.';
      const target = error === 'admin_required' ? '/admin/login' : '/login';
      navigate(target, { replace: true, state: { googleMessage: message } });
      return;
    }

    if (linked && linked !== 'ok') {
      navigate('/account', { replace: true, state: { googleMessage: ERROR_MESSAGES[linked] || ERROR_MESSAGES.link_failed } });
      return;
    }

    // Đăng nhập/link thành công: làm mới phiên từ server trước khi chuyển tiếp,
    // không tin cache localStorage để xác định quyền.
    refresh().finally(() => navigate(destination, { replace: true, state: linked === 'ok' ? { googleNotice: 'Đã liên kết Google.' } : undefined }));
  }, [location.search, navigate, refresh]);

  // Tránh render trống trong lúc chờ điều hướng.
  return <main className="main-content"><div className="container"><p>Đang hoàn tất đăng nhập Google…</p></div></main>;
}

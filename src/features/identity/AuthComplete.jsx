import { useEffect } from 'react';
import { Link, useNavigate, useSearchParams } from 'react-router-dom';
import { useAuth } from '../../auth/AuthContext';
import ApiStatus from '../../components/ApiStatus';

const ERRORS = {
  cancelled: 'Bạn đã hủy đăng nhập Google.',
  provider_error: 'Nhà cung cấp Google báo lỗi. Vui lòng thử lại.',
  invalid_state: 'Phiên đăng nhập Google không hợp lệ hoặc đã hết hạn. Vui lòng thử lại.',
  email_unverified: 'Google chưa xác minh email này. Vui lòng xác minh email trước.',
  email_conflict: 'Email này đã có tài khoản. Vui lòng đăng nhập bằng mật khẩu rồi liên kết Google trong Trang tài khoản.',
  email_unconfirmed: 'Tài khoản chưa xác minh email. Vui lòng kiểm tra hộp thư.',
  admin_required: 'Tài khoản Google này không có quyền quản trị.',
  account_unavailable: 'Tài khoản bị khóa hoặc không còn hoạt động.',
  subject_mismatch: 'Danh tính Google không khớp với tài khoản hiện tại.',
};

export default function AuthComplete() {
  const { status, error: sessionError, refresh, isAuthenticated } = useAuth();
  const [params] = useSearchParams();
  const errorParam = params.get('error');
  const linkedParam = params.get('linked');
  const message = errorParam ? (ERRORS[errorParam] || 'Đăng nhập Google không thành công.')
    : linkedParam ? (linkedParam === 'ok' ? 'Đã liên kết Google thành công.' : (ERRORS[linkedParam] || 'Không thể liên kết Google.'))
      : '';
  const navigate = useNavigate();

  useEffect(() => {
    let active = true;
    // Sau callback Google: gọi refresh /auth/me để xác định trạng thái từ server, không tin cache.
    if (message) return;
    refresh().then(() => {
      if (!active) return;
      const raw = params.get('returnUrl');
      const safe = raw && raw.startsWith('/') && !raw.startsWith('//') && !raw.includes('\\') ? raw : '/account';
      navigate(safe, { replace: true });
    });
    return () => { active = false; };
  }, [params, refresh, navigate, message]);

  return (
    <main className="main-content"><div className="container">
      <section className="auth-card">
        <h1>Hoàn tất đăng nhập Google</h1>
        <ApiStatus loading={status === 'loading' && !message} error={sessionError} retry={refresh} />
        {message && <p role="alert" className="api-error">{message}</p>}
        {isAuthenticated && !message && <p>Đang chuyển hướng…</p>}
        <p><Link to="/login">Về đăng nhập</Link> · <Link to="/account">Trang tài khoản</Link></p>
      </section>
    </div></main>
  );
}

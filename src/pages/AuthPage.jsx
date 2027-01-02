import { useEffect, useState } from 'react';
import { Link, Navigate, useLocation, useNavigate } from 'react-router-dom';
import { useAuth } from '../auth/AuthContext';
import { apiError } from '../api/client';
import ApiStatus from '../components/ApiStatus';
import { authApi } from '../api/auth';

export default function AuthPage({ mode }) {
  const registering = mode === 'register';
  const admin = mode === 'admin';
  const { login, adminLogin, register, status, isAuthenticated, error: sessionError, backgroundError, refresh } = useAuth();
  const navigate = useNavigate();
  const location = useLocation();
  const googleRouteMessage = location.state?.googleMessage || '';
  const from = location.state?.from;
  const home = admin ? '/admin' : '/account';
  // Chỉ giữ path nội bộ sạch (không kèm query như ?setup=1), nhưng vẫn bảo toàn returnUrl
  // có query hợp lệ từ guard (ví dụ /blog/new?from=... hay /admin/users?tab=all).
  const fromPath = typeof from === 'string' ? from.split(/[?#]/)[0] : '';
  const destination = typeof from === 'string' && from.startsWith('/') && !from.startsWith('//')
    && !from.includes('\\') && fromPath.startsWith('/') && !fromPath.startsWith('//')
    && !/^\/(login|register|admin\/login)([/?#]|$)/.test(fromPath)
    && !from.includes('setup=1') ? from : home;
  const [form, setForm] = useState({ email: '', displayName: '', password: '', confirmation: '' });
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const [pendingEmail, setPendingEmail] = useState('');
  const [unconfirmedEmail, setUnconfirmedEmail] = useState('');
  const [resendCooldown, setResendCooldown] = useState(0);
  const [resendMessage, setResendMessage] = useState('');
  const [resendMessageKey, setResendMessageKey] = useState(0);
  const [googleEnabled, setGoogleEnabled] = useState(null);
  // Thông báo lỗi Google hoàn toàn suy từ route state do callback chuyển hướng tới;
  // không đồng bộ state trong effect để tránh render cascade và giữ lại thông báo cũ.
  const googleMessage = googleRouteMessage;

  // FE-08: cooldown 60s sau gửi thành công/429 để tránh spam request.
  useEffect(() => {
    if (resendCooldown <= 0) return undefined;
    const timer = setTimeout(() => setResendCooldown(value => value - 1), 1000);
    return () => clearTimeout(timer);
  }, [resendCooldown]);

  useEffect(() => {
    if (registering || pendingEmail) return;
    let active = true;
    authApi.googleConfig().then(data => { if (active) setGoogleEnabled(Boolean(data.enabled)); })
      .catch(() => { if (active) setGoogleEnabled(false); });
    return () => { active = false; };
  }, [registering, pendingEmail]);

  function startGoogle() {
    const destinationParam = destination !== '/account' ? `&returnUrl=${encodeURIComponent(destination)}` : '';
    window.location.assign(authApi.googleStartUrl(admin ? 'admin' : 'site') + destinationParam);
  }

  async function submit(event) {
    event.preventDefault();
    if (busy) return;
    setError('');
    setResendMessage('');
    if (registering && form.password !== form.confirmation) {
      setError('Mật khẩu nhập lại không khớp.');
      return;
    }
    const email = form.email.trim();
    setBusy(true);
    try {
      if (registering) {
        await register({ email, displayName: form.displayName.trim(), password: form.password });
        setPendingEmail(email);
        return; // P2: 202, chưa cấp phiên; giữ lại email để gửi lại thư.
      }
      await (admin ? adminLogin : login)({ email, password: form.password });
      navigate(destination, { replace: true });
    } catch (err) {
      // Chỉ khi mật khẩu đúng nhưng email chưa xác nhận (403 email_unconfirmed)
      // mới mở luồng gửi lại thư; mọi lỗi khác giữ thông báo chung D19.
      if (err.response?.status === 403 && err.response?.data?.code === 'email_unconfirmed') {
        setUnconfirmedEmail(email);
        return;
      }
      setError(apiError(err));
    } finally { setBusy(false); }
  }

  async function resend() {
    const email = pendingEmail || unconfirmedEmail;
    if (!email || busy || resendCooldown > 0) return;
    setBusy(true); setError(''); setResendMessage('');
    try {
      await authApi.resendVerification(email);
      setResendMessage('Đã gửi lại email xác minh.');
      setResendCooldown(60);
      setResendMessageKey(key => key + 1);
    } catch (err) {
      setError(apiError(err));
      // 429 ở đây đã được backend tính theo cooldown 60s; không nhân thêm UI cooldown
      // để fixture có thể mô phỏng hết hạn rồi bấm lại ngay (xem R1-04).
      if (err.response?.status === 429) setResendCooldown(0);
    } finally { setBusy(false); }
  }

  const change = event => setForm(previous => ({ ...previous, [event.target.name]: event.target.value }));
  // Không tin cache localStorage khi quyết định redirect: /login phải chờ /auth/me xác nhận
  // trạng thái mới nhất từ server (ví dụ sau khi đặt mật khẩu lần đầu thì hasPassword đã đổi).
  if (status !== 'loading' && isAuthenticated && !registering) return <Navigate to={destination} replace />;
  return (
    <main className="main-content"><div className="container">
      <div className="dd-auth-layout">
      <section className="auth-card">
        <h1>{registering ? 'Tạo tài khoản' : admin ? 'Đăng nhập quản trị' : 'Đăng nhập'}</h1>
        {pendingEmail || unconfirmedEmail ? <>
          <p>Kiểm tra hộp thư <strong>{pendingEmail || unconfirmedEmail}</strong> để xác minh email trước khi đăng nhập.</p>
          <div className="post-actions">
            <button type="button" disabled={busy || resendCooldown > 0} onClick={resend}>
              {busy ? 'Đang gửi…' : resendCooldown > 0 ? `Gửi lại sau ${resendCooldown}s` : 'Gửi lại thư xác minh'}
            </button>
            {pendingEmail && <Link to="/login">Đi tới đăng nhập</Link>}
            {unconfirmedEmail && <button type="button" className="dd-btn dd-btn-ghost" disabled={busy} onClick={() => { setUnconfirmedEmail(''); setError(''); setResendMessage(''); }}>Quay lại đăng nhập</button>}
          </div>
          {resendMessage && <p key={resendMessageKey} role="status">{resendMessage}</p>}
          {error && <p role="alert" className="api-error">{error}</p>}
        </> : <>
          <p>{registering ? 'Đăng ký để viết và quản lý bài viết của bạn.' : admin ? 'Chỉ dành cho quản trị viên đã xác minh email.' : 'Chào mừng bạn trở lại Nhật Ký Lập Trình.'}</p>
          {(sessionError || backgroundError) && <ApiStatus loading={false} error={sessionError || backgroundError} retry={() => refresh(false)} />}
          <form onSubmit={submit} className="post-editor auth-form">
            <fieldset disabled={busy || status === 'error'}>
              <label htmlFor="email">Email</label>
              <input id="email" name="email" type="email" autoComplete="email" required maxLength={254} value={form.email} onChange={change} />
              {registering && <>
                <label htmlFor="displayName">Tên hiển thị</label>
                <input id="displayName" name="displayName" type="text" required minLength={2} maxLength={80} value={form.displayName} onChange={change} />
              </>}
              <label htmlFor="password">Mật khẩu</label>
              <input id="password" name="password" type="password" autoComplete={registering ? 'new-password' : 'current-password'} required minLength={registering ? 12 : undefined} maxLength={128} value={form.password} onChange={change} aria-describedby={registering ? 'password-help' : undefined} />
              {registering && <>
                <p id="password-help" className="auth-hint">Dùng 12–128 ký tự. Có thể dùng một cụm từ dài, dễ nhớ.</p>
                <label htmlFor="confirmation">Nhập lại mật khẩu</label>
                <input id="confirmation" name="confirmation" type="password" autoComplete="new-password" required maxLength={128} value={form.confirmation} onChange={change} />
              </>}
              <div className="post-actions"><button type="submit">{busy ? 'Đang xử lý…' : registering ? 'Đăng ký' : 'Đăng nhập'}</button></div>
            </fieldset>
            {error && <p role="alert" className="api-error">{error}</p>}
          </form>
          {!registering && <>
            <div className="dd-auth-divider" aria-hidden="true">hoặc</div>
            {googleEnabled === false
              ? <p className="dd-google-status dd-google-unconfigured">Đăng nhập Google chưa được cấu hình trên máy chủ này. Vui lòng đăng nhập bằng mật khẩu.</p>
              : <button type="button" className="dd-google-signin" disabled={busy || googleEnabled === null || status === 'loading'} onClick={startGoogle}>
                  <span className="dd-google-g-mark" aria-hidden="true">G</span> Tiếp tục với Google
                </button>}
            {googleMessage && <p role="alert" className="api-error">{googleMessage}</p>}
            {location.state?.googleNotice && <p role="status" className="dd-state">{location.state.googleNotice}</p>}
          </>}
          <p>{registering ? 'Đã có tài khoản? ' : 'Chưa có tài khoản? '}
            <Link to={registering ? '/login' : '/register'} state={{ from: destination }}>{registering ? 'Đăng nhập' : 'Đăng ký'}</Link>
          </p>
        </>}
      </section>
      <aside className="dd-auth-aside" aria-hidden="true">
        <h2>Nhật ký học lập trình</h2>
        <p>Ghi lại bài học thực tế, lỗi thường gặp và kinh nghiệm triển khai dự án — bền bỉ mỗi ngày.</p>
        <div className="hero-notebook-lines"><span></span><span></span><span></span></div>
        <div className="dd-auth-code"><span className="tok-k">const</span> nhatKy = <span className="tok-s">&quot;mỗi ngày một bài học&quot;</span>;</div>
      </aside>
      </div>
    </div></main>
  );
}


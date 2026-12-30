import { useState } from 'react';
import { Link, useLocation } from 'react-router-dom';
import { authApi } from '../api/auth';
import { apiError } from '../api/client';

// Đọc token từ fragment #token=... rồi xóa khỏi URL trước khi xác nhận (GET không tự xác nhận).
export default function VerifyEmail() {
  const location = useLocation();
  const [token, setToken] = useState(() => new URLSearchParams(location.hash.replace(/^#/, '')).get('token') ?? '');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const [done, setDone] = useState(false);

  async function verify(event) {
    event.preventDefault();
    if (busy || !token) return;
    setBusy(true); setError('');
    try {
      await authApi.verifyEmail(token);
      setToken('');
      window.history.replaceState(null, '', location.pathname);
      setDone(true);
    } catch (err) { setError(apiError(err)); }
    finally { setBusy(false); }
  }

  return (
    <main className="main-content"><div className="container">
      <section className="auth-card">
        <h1>Xác minh email</h1>
        {done ? <>
          <p>Email đã được xác minh. Bạn có thể đăng nhập ngay.</p>
          <Link to="/login">Đi tới đăng nhập</Link>
        </> : <form onSubmit={verify} className="post-editor auth-form">
          <label htmlFor="verify-token">Mã xác minh</label>
          <input id="verify-token" value={token} onChange={e => setToken(e.target.value)} required />
          <div className="post-actions"><button type="submit" disabled={busy || !token}>{busy ? 'Đang xác minh…' : 'Xác nhận email'}</button></div>
          {error && <p role="alert" className="api-error">{error}</p>}
          <p><Link to="/login">Về đăng nhập</Link></p>
        </form>}
      </section>
    </div></main>
  );
}

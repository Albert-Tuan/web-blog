import { useState } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { useAuth } from '../auth/AuthContext';
import { authApi } from '../api/auth';
import { apiError } from '../api/client';

export default function Account() {
  const { user, logout, refresh } = useAuth();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const [profile, setProfile] = useState(null);
  const [form, setForm] = useState(null);
  const [passwordForm, setPasswordForm] = useState({ currentPassword: '', newPassword: '', confirmation: '' });
  const [message, setMessage] = useState('');
  const navigate = useNavigate();

  async function loadProfile() {
    const data = await authApi.profile();
    setProfile(data);
    setForm({ displayName: data.displayName, birthYear: data.birthYear ?? '', address: data.address ?? '', phoneNumber: data.phoneNumber ?? '', version: data.version });
  }

  async function saveProfile(event) {
    event.preventDefault();
    if (busy) return;
    setBusy(true); setError(''); setMessage('');
    try {
      await authApi.updateProfile({
        displayName: form.displayName.trim(),
        birthYear: form.birthYear === '' ? null : Number(form.birthYear),
        address: form.address.trim() || null,
        phoneNumber: form.phoneNumber.trim() || null,
        version: form.version,
      });
      setMessage('Đã cập nhật hồ sơ.');
      await refresh();
      await loadProfile();
    } catch (err) { setError(apiError(err)); }
    finally { setBusy(false); }
  }

  async function changePassword(event) {
    event.preventDefault();
    if (busy) return;
    setError(''); setMessage('');
    if (passwordForm.newPassword !== passwordForm.confirmation) {
      setError('Mật khẩu mới nhập lại không khớp.'); return;
    }
    setBusy(true);
    try {
      await authApi.changePassword({ currentPassword: passwordForm.currentPassword, newPassword: passwordForm.newPassword });
      await logout();
      navigate('/login', { replace: true });
    } catch (err) { setError(apiError(err)); setBusy(false); }
  }

  async function signOut() {
    if (busy) return;
    setBusy(true); setError('');
    try { await logout(); navigate('/login', { replace: true }); }
    catch (err) { setError(apiError(err)); setBusy(false); }
  }

  return (
    <main className="main-content"><div className="container">
      <section className="auth-card">
        <h1>Tài khoản của bạn</h1>
        <dl className="account-details">
          <dt>Email</dt><dd>{user.email}</dd>
          <dt>Tên hiển thị</dt><dd>{user.displayName ?? 'Thành viên'}</dd>
          <dt>Vai trò</dt><dd>{user.role === 'Admin' ? 'Quản trị viên' : 'Thành viên'}</dd>
          <dt>Mã người dùng</dt><dd>{user.id}</dd>
          <dt>Ngày đăng ký</dt><dd>{new Date(user.createdAt).toLocaleString('vi-VN')}</dd>
        </dl>
        <div className="post-actions">
          <Link to="/blog/new">Viết bài mới</Link>
          <button type="button" disabled={busy} onClick={signOut}>{busy ? 'Đang đăng xuất…' : 'Đăng xuất'}</button>
        </div>
        {profile === null && !error && <button type="button" onClick={() => loadProfile().catch(err => setError(apiError(err)))}>Xem / chỉnh sửa hồ sơ</button>}
        {form && <form onSubmit={saveProfile} className="post-editor auth-form">
          <h2>Hồ sơ cá nhân</h2>
          <label htmlFor="displayName">Tên hiển thị</label>
          <input id="displayName" required minLength={2} maxLength={80} value={form.displayName} onChange={e => setForm({ ...form, displayName: e.target.value })} />
          <label htmlFor="birthYear">Năm sinh</label>
          <input id="birthYear" type="number" min="1900" max={2026} value={form.birthYear} onChange={e => setForm({ ...form, birthYear: e.target.value })} />
          <label htmlFor="address">Địa chỉ</label>
          <input id="address" maxLength={255} value={form.address} onChange={e => setForm({ ...form, address: e.target.value })} />
          <label htmlFor="phoneNumber">Số điện thoại</label>
          <input id="phoneNumber" maxLength={20} value={form.phoneNumber} onChange={e => setForm({ ...form, phoneNumber: e.target.value })} />
          <div className="post-actions"><button type="submit" disabled={busy}>Lưu hồ sơ</button></div>
        </form>}
        <form onSubmit={changePassword} className="post-editor auth-form">
          <h2>Đổi mật khẩu</h2>
          {user.hasPassword === false ? <p>Tài khoản chưa có mật khẩu; vui lòng thiết lập qua luồng Google.</p> : <>
            <label htmlFor="currentPassword">Mật khẩu hiện tại</label>
            <input id="currentPassword" type="password" required value={passwordForm.currentPassword} onChange={e => setPasswordForm({ ...passwordForm, currentPassword: e.target.value })} />
            <label htmlFor="newPassword">Mật khẩu mới</label>
            <input id="newPassword" type="password" required minLength={12} maxLength={128} value={passwordForm.newPassword} onChange={e => setPasswordForm({ ...passwordForm, newPassword: e.target.value })} />
            <label htmlFor="confirmation">Nhập lại mật khẩu mới</label>
            <input id="confirmation" type="password" required value={passwordForm.confirmation} onChange={e => setPasswordForm({ ...passwordForm, confirmation: e.target.value })} />
            <div className="post-actions"><button type="submit" disabled={busy}>Đổi mật khẩu</button></div>
          </>}
        </form>
        {message && <p role="status">{message}</p>}
        {error && <p role="alert" className="api-error">{error}</p>}
      </section>
    </div></main>
  );
}

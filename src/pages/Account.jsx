import { useEffect, useState } from 'react';
import { Link, useLocation, useNavigate, useSearchParams } from 'react-router-dom';
import { useAuth } from '../auth/AuthContext';
import { authApi } from '../api/auth';
import { apiError } from '../api/client';
import '../features/identity/GoogleAccountUI.css';

const CURRENT_YEAR = new Date().getFullYear();

const NO_NOTICE = { area: '', text: '', isError: false };

// Hiện thông báo ngay cạnh nút vừa bấm: mỗi khu vực chỉ hiện thông báo của mình.
function Notice({ notice, area }) {
  if (notice.area !== area || !notice.text) return null;
  return notice.isError
    ? <p role="alert" className="api-error">{notice.text}</p>
    : <p role="status" className="auth-hint">{notice.text}</p>;
}

export default function Account() {
  const { user, logout, refresh } = useAuth();
  const [busy, setBusy] = useState(false);
  const location = useLocation();
  // Vừa quay về từ Google thì kết quả liên kết nằm trong location.state.
  const [notice, setNotice] = useState(() => {
    const { googleMessage, googleNotice } = location.state ?? {};
    return googleMessage || googleNotice
      ? { area: 'google', text: googleMessage || googleNotice, isError: Boolean(googleMessage) }
      : NO_NOTICE;
  });
  const showMessage = (area, text) => setNotice({ area, text, isError: false });
  const showError = (area, text) => setNotice({ area, text, isError: true });
  // CODE-03: lỗi tải hồ sơ để riêng, không làm mất nút mở hồ sơ hay các khu vực khác.
  const [profileError, setProfileError] = useState('');
  const [profileState, setProfileState] = useState('idle'); // idle | loading | success | error
  const [, setProfile] = useState(null);
  const [form, setForm] = useState(null);
  const [passwordForm, setPasswordForm] = useState({ currentPassword: '', newPassword: '', confirmation: '' });
  const [setupForm, setSetupForm] = useState({ newPassword: '', confirmation: '' });
  const [googleEnabled, setGoogleEnabled] = useState(false);
  const [googleLink, setGoogleLink] = useState(undefined); // undefined: đang tải, null: tải lỗi
  const [params] = useSearchParams();
  const navigate = useNavigate();
  const setupMode = params.get('setup') === '1';

  useEffect(() => {
    let active = true;
    authApi.googleConfig().then(data => { if (active) setGoogleEnabled(Boolean(data.enabled)); })
      .catch(() => {});
    authApi.getGoogleLinkStatus().then(data => { if (active) setGoogleLink(data); })
      .catch(() => { if (active) setGoogleLink(null); });
    return () => { active = false; };
  }, [user?.id]);

  async function loadProfile() {
    setProfileState('loading');
    setProfileError('');
    try {
      const data = await authApi.profile();
      setProfile(data);
      setForm({ displayName: data.displayName, birthYear: data.birthYear ?? '', address: data.address ?? '', phoneNumber: data.phoneNumber ?? '', version: data.version });
      setProfileState('success');
      return data;
    } catch (err) {
      setProfileState('error');
      setProfileError(apiError(err));
      throw err;
    }
  }

  async function saveProfile(event) {
    event.preventDefault();
    if (busy) return;
    setBusy(true); setNotice(NO_NOTICE); setProfileError('');
    const submitted = { ...form };
    try {
      const updated = await authApi.updateProfile({
        displayName: form.displayName.trim(),
        birthYear: form.birthYear === '' ? null : Number(form.birthYear),
        address: form.address.trim() || null,
        phoneNumber: form.phoneNumber.trim() || null,
        version: form.version,
      });
      // CODE-02: PUT trả ProfileResponse mới (kèm Version mới). Dùng ngay dữ liệu
      // này để không phải GET lại và không unmount trang bằng refresh() mặc định.
      if (updated && typeof updated === 'object' && 'version' in updated) {
        setProfile(updated);
        setForm({
          displayName: updated.displayName ?? submitted.displayName,
          birthYear: updated.birthYear ?? '',
          address: updated.address ?? '',
          phoneNumber: updated.phoneNumber ?? '',
          version: updated.version,
        });
        setProfileState('success');
      }
      showMessage('profile', 'Đã cập nhật hồ sơ.');
      // Background refresh chỉ đồng bộ phiên/tên trên Header; không chuyển
      // status thành loading nên Account và thông báo không bị unmount.
      // Nếu phiên đã hết hạn, 401 ở background vẫn được AuthProvider xử lý.
      await refresh(true);
      if (!updated || typeof updated !== 'object' || !('version' in updated)) {
        try { await loadProfile(); }
        catch { setProfileError('Đã lưu hồ sơ, nhưng chưa tải lại được thông tin mới nhất. Vui lòng thử lại.'); }
      }
    } catch (err) { showError('profile', apiError(err)); }
    finally { setBusy(false); }
  }

  async function changePassword(event) {
    event.preventDefault();
    if (busy) return;
    setNotice(NO_NOTICE);
    if (passwordForm.newPassword !== passwordForm.confirmation) {
      showError('password', 'Mật khẩu mới nhập lại không khớp.'); return;
    }
    setBusy(true);
    try {
      await authApi.changePassword({ currentPassword: passwordForm.currentPassword, newPassword: passwordForm.newPassword });
      await logout();
      navigate('/login', { replace: true });
    } catch (err) { showError('password', apiError(err)); setBusy(false); }
  }

  async function setupPassword(event) {
    event.preventDefault();
    if (busy) return;
    setNotice(NO_NOTICE);
    if (setupForm.newPassword !== setupForm.confirmation) {
      showError('setup', 'Mật khẩu mới nhập lại không khớp.'); return;
    }
    setBusy(true);
    try {
      await authApi.passwordSetup({ newPassword: setupForm.newPassword });
      await logout();
      navigate('/login', { replace: true });
    } catch (err) { showError('setup', apiError(err)); setBusy(false); }
  }

  async function startSetup() {
    setNotice(NO_NOTICE); setBusy(true);
    try {
      const { startUrl } = await authApi.passwordSetupStart();
      window.location.assign(startUrl);
    } catch (err) { showError('password', apiError(err)); setBusy(false); }
  }

  async function linkGoogle() {
    setNotice(NO_NOTICE); setBusy(true);
    try {
      const { startUrl } = await authApi.startGoogleLink();
      window.location.assign(startUrl);
    } catch (err) { showError('google', apiError(err)); setBusy(false); }
  }

  async function unlinkGoogle() {
    setNotice(NO_NOTICE); setBusy(true);
    try {
      await authApi.unlinkGoogle();
      setGoogleLink({ linked: false, hasPassword: true, canUnlink: false });
      showMessage('google', 'Đã gỡ liên kết Google.');
    } catch (err) { showError('google', apiError(err)); }
    finally { setBusy(false); }
  }

  async function signOut() {
    if (busy) return;
    setBusy(true); setNotice(NO_NOTICE);
    try { await logout(); navigate('/login', { replace: true }); }
    catch (err) { showError('account', apiError(err)); setBusy(false); }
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
          <dt>Mật khẩu</dt><dd>{user.hasPassword ? 'Đã thiết lập' : 'Chưa có (tài khoản Google)'}</dd>
        </dl>
        <Notice notice={notice} area="account" />
        <div className="post-actions">
          <Link to="/blog/new">Viết bài mới</Link>
          <button type="button" disabled={busy} onClick={signOut}>{busy ? 'Đang đăng xuất…' : 'Đăng xuất'}</button>
        </div>
        <div className="dd-google-box">
          <h2>Liên kết Google</h2>
          <p className="dd-google-status">
            {googleLink === undefined ? 'Đang tải trạng thái liên kết…'
              : googleLink?.linked ? 'Tài khoản đã liên kết với Google.' : googleLink && 'Tài khoản chưa liên kết với Google.'}
          </p>
          {!googleEnabled
            ? <p>Google Login chưa được cấu hình trên máy chủ này.</p>
            : <div className="post-actions dd-google-actions">
                {googleLink === null
                  ? <span role="status">Không tải được trạng thái liên kết Google.</span>
                  : googleLink && <>
                      {!googleLink.linked
                        ? <button type="button" disabled={busy} onClick={linkGoogle}>Liên kết Google</button>
                        : <button type="button" className="dd-btn dd-btn-ghost" disabled={busy || !googleLink.canUnlink} onClick={unlinkGoogle}>Gỡ liên kết Google</button>}
                      {!googleLink.linked && <span>Cần vừa đăng nhập bằng mật khẩu thì mới liên kết được.</span>}
                      {googleLink.linked && !googleLink.canUnlink && <span>Hãy đặt mật khẩu trước khi gỡ, để không mất cách đăng nhập.</span>}
                    </>}
              </div>}
          <Notice notice={notice} area="google" />
        </div>
        {profileState !== 'success' && <div className="post-actions dd-profile-actions">
          <button type="button" disabled={profileState === 'loading'} onClick={() => loadProfile().catch(() => {})}>
            {profileState === 'loading' ? 'Đang tải hồ sơ…' : profileState === 'error' ? 'Thử lại tải hồ sơ' : 'Xem / chỉnh sửa hồ sơ'}
          </button>
          {profileError && <p role="alert" className="api-error">{profileError}</p>}
        </div>}
        {form && <form onSubmit={saveProfile} className="post-editor auth-form">
          <h2>Hồ sơ cá nhân</h2>
          <label htmlFor="displayName">Tên hiển thị</label>
          <input id="displayName" required minLength={2} maxLength={80} value={form.displayName} onChange={e => setForm({ ...form, displayName: e.target.value })} />
          <label htmlFor="birthYear">Năm sinh</label>
          <input id="birthYear" type="number" min="1900" max={CURRENT_YEAR} value={form.birthYear} onChange={e => setForm({ ...form, birthYear: e.target.value })} />
          <label htmlFor="address">Địa chỉ</label>
          <input id="address" maxLength={255} value={form.address} onChange={e => setForm({ ...form, address: e.target.value })} />
          <label htmlFor="phoneNumber">Số điện thoại</label>
          <input id="phoneNumber" maxLength={20} value={form.phoneNumber} onChange={e => setForm({ ...form, phoneNumber: e.target.value })} />
          <Notice notice={notice} area="profile" />
          <div className="post-actions"><button type="submit" disabled={busy}>Lưu hồ sơ</button></div>
        </form>}
        <form onSubmit={changePassword} className="post-editor auth-form">
          <h2>{user.hasPassword === false ? 'Đặt mật khẩu' : 'Đổi mật khẩu'}</h2>
          {user.hasPassword === false
            ? <div>
                <p>Tài khoản chưa có mật khẩu. Để đặt mật khẩu lần đầu cần xác minh lại danh tính Google.</p>
                <Notice notice={notice} area="password" />
                <div className="post-actions">
                  <button type="button" disabled={busy} onClick={startSetup}>Bắt đầu thiết lập mật khẩu với Google</button>
                </div>
              </div>
            : <>
                <label htmlFor="currentPassword">Mật khẩu hiện tại</label>
                <input id="currentPassword" type="password" required value={passwordForm.currentPassword} onChange={e => setPasswordForm({ ...passwordForm, currentPassword: e.target.value })} />
                <label htmlFor="newPassword">Mật khẩu mới</label>
                <input id="newPassword" type="password" required minLength={12} maxLength={128} value={passwordForm.newPassword} onChange={e => setPasswordForm({ ...passwordForm, newPassword: e.target.value })} />
                <label htmlFor="confirmation">Nhập lại mật khẩu mới</label>
                <input id="confirmation" type="password" required value={passwordForm.confirmation} onChange={e => setPasswordForm({ ...passwordForm, confirmation: e.target.value })} />
                <Notice notice={notice} area="password" />
                <div className="post-actions"><button type="submit" disabled={busy}>Đổi mật khẩu</button></div>
              </>}
        </form>
        {setupMode && <form onSubmit={setupPassword} className="post-editor auth-form">
          <h2>Đặt mật khẩu lần đầu</h2>
          <label htmlFor="setupNewPassword">Mật khẩu mới</label>
          <input id="setupNewPassword" type="password" required minLength={12} maxLength={128} value={setupForm.newPassword} onChange={e => setSetupForm({ ...setupForm, newPassword: e.target.value })} />
          <label htmlFor="setupConfirmation">Nhập lại mật khẩu mới</label>
          <input id="setupConfirmation" type="password" required value={setupForm.confirmation} onChange={e => setSetupForm({ ...setupForm, confirmation: e.target.value })} />
          <Notice notice={notice} area="setup" />
          <div className="post-actions"><button type="submit" disabled={busy}>Lưu mật khẩu</button></div>
        </form>}
      </section>
    </div></main>
  );
}

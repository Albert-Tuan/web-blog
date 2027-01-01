import { useEffect, useId, useState } from 'react';
import { Link, useLocation } from 'react-router-dom';
import { useAuth } from '../auth/AuthContext';
import { routesFor } from '../shared/routes';

// Header điều hướng: menu lấy từ manifest, không hardcode trùng đường dẫn với manifest.
// main: công khai · account: đã đăng nhập · admin: chỉ Admin.
// Trên <=900px có nút mở/đóng menu với aria-expanded/aria-controls, Escape và tự đóng khi chọn route.
export default function Header() {
  const location = useLocation();
  const { user, isAuthenticated, status, logout } = useAuth();
  const [menuOpen, setMenuOpen] = useState(false);
  const navId = useId();
  const isActive = path => path === '/'
    ? location.pathname === '/'
    : location.pathname === path || location.pathname.startsWith(`${path}/`);

  const mainLinks = routesFor('main');
  const accountLinks = isAuthenticated ? routesFor('account') : [];
  const adminLinks = user?.role === 'Admin' ? routesFor('admin') : [];

  // Đóng menu khi bấm Escape hoặc mở rộng màn hình; chuyển route tự đóng qua
  // closeOnLink trên từng liên kết (không setState đồng bộ trong effect).
  useEffect(() => {
    const onKey = event => { if (event.key === 'Escape') setMenuOpen(false); };
    const media = window.matchMedia('(min-width: 901px)');
    const onWide = () => { if (media.matches) setMenuOpen(false); };
    document.addEventListener('keydown', onKey);
    media.addEventListener('change', onWide);
    return () => {
      document.removeEventListener('keydown', onKey);
      media.removeEventListener('change', onWide);
    };
  }, []);

  const closeOnLink = () => setMenuOpen(false);

  return (
    <header className="header">
      <div className="container header-content">
        <Link to="/" className="logo" onClick={closeOnLink}>
          <div className="logo-icon" aria-hidden="true">📔</div>
          <div className="logo-text">
            DevDiary
            <span>Nhật ký lập trình</span>
          </div>
        </Link>

        <div className="auth-nav" aria-label="Tài khoản">
          {status === 'loading' ? <span role="status">Đang kiểm tra phiên…</span> : isAuthenticated ? (
            <>
              <Link to="/account" className="header-account-link" onClick={closeOnLink}>{user.displayName || user.email}</Link>
              {user.role === 'Admin' && <span className="dd-badge header-desktop-only">Admin</span>}
              <Link to="/blog/new" className="dd-link-strong header-desktop-only" onClick={closeOnLink}>Viết bài</Link>
              <button type="button" className="dd-link-button header-desktop-only" onClick={() => { closeOnLink(); logout(); }}>Đăng xuất</button>
            </>
          ) : (
            <>
              <Link to="/login" onClick={closeOnLink}>Đăng nhập</Link>
              <Link to="/register" className="header-desktop-only" onClick={closeOnLink}>Đăng ký</Link>
            </>
          )}
        </div>

        <button type="button" className="menu-toggle" aria-expanded={menuOpen} aria-controls={navId}
          aria-label={menuOpen ? 'Đóng menu điều hướng' : 'Mở menu điều hướng'}
          onClick={() => setMenuOpen(open => !open)}>
          {menuOpen ? 'Đóng menu' : 'Menu'}
        </button>
      </div>

      <nav id={navId} className={`navbar${menuOpen ? ' is-open' : ''}`} aria-label="Điều hướng chính">
        <div className="container">
          <button
            type="button"
            className="dd-nav-toggle"
            aria-expanded={menuOpen}
            aria-controls="dd-main-nav"
            onClick={() => setMenuOpen(open => !open)}
          >
            {menuOpen ? '✕ Đóng menu' : '☰ Menu'}
          </button>
          <ul id="dd-main-nav" className={`nav-list ${menuOpen ? 'is-open' : ''}`}>
            {mainLinks.map(route => (
              <li key={route.path}>
                <Link to={route.path} onClick={closeOnLink}
                  className={isActive(route.path) ? 'active' : ''}
                  aria-current={isActive(route.path) ? 'page' : undefined}>
                  {route.label}
                </Link>
              </li>
            ))}
            {(accountLinks.length > 0 || adminLinks.length > 0) && (
              <li className="nav-divider" aria-hidden="true" />
            )}
            {accountLinks.map(route => (
              <li key={route.path}>
                <Link to={route.path} onClick={closeOnLink}
                  className={isActive(route.path) ? 'active' : ''}
                  aria-current={isActive(route.path) ? 'page' : undefined}>
                  {route.label}
                </Link>
              </li>
            ))}
            {adminLinks.map(route => (
              <li key={route.path} className="nav-admin-item">
                <Link to={route.path} onClick={closeOnLink}
                  className={isActive(route.path) ? 'active' : ''}
                  aria-current={isActive(route.path) ? 'page' : undefined}>
                  ⛭ {route.label}
                </Link>
              </li>
            ))}
            <li className="mobile-account-actions">
              {isAuthenticated ? <>
                <Link to="/blog/new" onClick={closeOnLink}>Viết bài</Link>
                <Link to="/account" onClick={closeOnLink}>Tài khoản</Link>
                <button type="button" className="dd-link-button" onClick={() => { closeOnLink(); logout(); }}>Đăng xuất</button>
              </> : <>
                <Link to="/register" onClick={closeOnLink}>Đăng ký</Link>
              </>}
            </li>
          </ul>
        </div>
      </nav>
    </header>
  );
}

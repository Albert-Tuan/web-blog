import { useState } from 'react';
import { Link, useLocation } from 'react-router-dom';
import { useAuth } from '../auth/AuthContext';
import { routesFor } from '../shared/routes';

// Header điều hướng: menu lấy từ manifest, không hardcode trùng đường dẫn với manifest.
// main: công khai · account: đã đăng nhập · admin: chỉ Admin.
export default function Header() {
  const location = useLocation();
  const { user, isAuthenticated, status, logout } = useAuth();
  const [menuOpen, setMenuOpen] = useState(false);

  const isActive = path => path === '/'
    ? location.pathname === '/'
    : location.pathname === path || location.pathname.startsWith(`${path}/`);

  const mainLinks = routesFor('main');
  const accountLinks = isAuthenticated ? routesFor('account') : [];
  const adminLinks = user?.role === 'Admin' ? routesFor('admin') : [];

  return (
    <header className="header">
      <div className="container header-content">
        <Link to="/" className="logo" onClick={() => setMenuOpen(false)}>
          <div className="logo-icon" aria-hidden="true">📔</div>
          <div className="logo-text">
            DevDiary
            <span>Nhật ký lập trình</span>
          </div>
        </Link>

        <div className="auth-nav" aria-label="Tài khoản">
          {status === 'loading' ? <span role="status">Đang kiểm tra phiên…</span> : isAuthenticated ? (
            <>
              <Link to="/account">{user.displayName || user.email}</Link>
              {user.role === 'Admin' && <span className="dd-badge">Admin</span>}
              <Link to="/blog/new" className="dd-link-strong">Viết bài</Link>
              <button type="button" className="dd-link-button" onClick={() => logout()}>Đăng xuất</button>
            </>
          ) : (
            <>
              <Link to="/login">Đăng nhập</Link>
              <Link to="/register">Đăng ký</Link>
            </>
          )}
        </div>
      </div>

      <nav className="navbar" aria-label="Điều hướng chính">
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
                <Link
                  to={route.path}
                  className={isActive(route.path) ? 'active' : ''}
                  aria-current={isActive(route.path) ? 'page' : undefined}
                  onClick={() => setMenuOpen(false)}
                >
                  {route.label}
                </Link>
              </li>
            ))}
            {accountLinks.map(route => (
              <li key={route.path}>
                <Link
                  to={route.path}
                  className={isActive(route.path) ? 'active' : ''}
                  aria-current={isActive(route.path) ? 'page' : undefined}
                  onClick={() => setMenuOpen(false)}
                >
                  {route.label}
                </Link>
              </li>
            ))}
            {adminLinks.map(route => (
              <li key={route.path}>
                <Link
                  to={route.path}
                  className={isActive(route.path) ? 'active' : ''}
                  aria-current={isActive(route.path) ? 'page' : undefined}
                  onClick={() => setMenuOpen(false)}
                >
                  ⛭ {route.label}
                </Link>
              </li>
            ))}
          </ul>
        </div>
      </nav>
    </header>
  );
}

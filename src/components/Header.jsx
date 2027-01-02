import { useEffect, useId, useState } from 'react';
import { Link } from 'react-router-dom';
import { useAuth } from '../auth/AuthContext';
import { routesFor } from '../shared/routes';
import { useActivePath } from '../shared/useActivePath';
import AdminNav from './AdminNav';
import UserMenu from './UserMenu';

// Menu lấy từ manifest: main nằm trên thanh ngang, account nằm trong menu cá nhân,
// admin chỉ hiện trong khu quản trị (cột trái của AdminLayout, hoặc ngăn Menu trên điện thoại).
export default function Header({ admin = false }) {
  const { user, isAuthenticated, status, logout } = useAuth();
  const [menuOpen, setMenuOpen] = useState(false);
  const isActive = useActivePath();
  const navId = useId();
  const isAdmin = user?.role === 'Admin';
  const showAdmin = admin && isAdmin;
  const personalLinks = routesFor('account').filter(route => route.path !== '/blog/new');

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
  const navLink = route => (
    <Link to={route.path} onClick={closeOnLink} className={isActive(route.path) ? 'active' : ''}
      aria-current={isActive(route.path) ? 'page' : undefined}>
      {route.label}
    </Link>
  );

  return (
    <header className="header">
      <div className="container header-content">
        <Link to={showAdmin ? '/admin' : '/'} className="logo" onClick={closeOnLink}>
          <div className="logo-icon" aria-hidden="true">📔</div>
          <div className="logo-text">
            DevDiary
            <span>{showAdmin ? 'Khu quản trị' : 'Nhật ký lập trình'}</span>
          </div>
        </Link>

        <div className="auth-nav" aria-label="Tài khoản">
          {status === 'loading' ? <span role="status">Đang kiểm tra phiên…</span> : isAuthenticated ? (
            <>
              <Link to="/account" className="header-account-link header-mobile-only" onClick={closeOnLink}>{user.displayName || user.email}</Link>
              {showAdmin
                ? <Link to="/" className="header-desktop-only">Xem trang web</Link>
                : <Link to="/blog/new" className="dd-btn dd-btn-primary header-write header-desktop-only"
                    aria-current={isActive('/blog/new') ? 'page' : undefined}>Viết bài</Link>}
              <UserMenu name={user.displayName || user.email} links={personalLinks} isActive={isActive} isAdmin={isAdmin} onLogout={logout} />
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

      <nav id={navId} className={`navbar${menuOpen ? ' is-open' : ''}${showAdmin ? ' navbar-admin' : ''}`}
        aria-label={showAdmin ? 'Điều hướng quản trị' : 'Điều hướng chính'}>
        <div className="container">
          <ul className="nav-list">
            {showAdmin
              ? <AdminNav isActive={isActive} onSelect={closeOnLink} />
              : routesFor('main').map(route => <li key={route.path}>{navLink(route)}</li>)}
            <li className="mobile-account-actions">
              {isAuthenticated ? <>
                {showAdmin ? <Link to="/" onClick={closeOnLink}>Xem trang web</Link> : routesFor('account').map(route => (
                  <Link key={route.path} to={route.path} onClick={closeOnLink}
                    aria-current={isActive(route.path) ? 'page' : undefined}>{route.label}</Link>
                ))}
                {isAdmin && !admin && <Link to="/admin" onClick={closeOnLink}>Trang quản trị</Link>}
                <button type="button" className="dd-link-button" onClick={() => { closeOnLink(); logout(); }}>Đăng xuất</button>
              </> : <Link to="/register" onClick={closeOnLink}>Đăng ký</Link>}
            </li>
          </ul>
        </div>
      </nav>
    </header>
  );
}

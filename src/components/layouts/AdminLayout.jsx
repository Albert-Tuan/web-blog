import { Link, useLocation } from 'react-router-dom';
import Header from '../Header';
import Footer from '../Footer';
import { routesFor } from '../../shared/routes';

// Layout quản trị thống nhất cho mọi route layout === 'admin':
// sidebar desktop (240-264px) lấy từ manifest admin, mobile dùng drawer của Header.
// Giữ /admin/admins dù mockup thiếu vì manifest hiện hành có route này.
export default function AdminLayout({ children }) {
  const location = useLocation();
  const adminLinks = routesFor('admin');
  const activePath = adminLinks
    .map(route => route.path)
    .filter(path => location.pathname === path || (path !== '/admin' && location.pathname.startsWith(`${path}/`)))
    .sort((a, b) => b.length - a.length)[0];

  return (
    <div className="dd-layout dd-layout-admin">
      <Header />
      <div className="container dd-admin-shell">
        <aside className="dd-admin-sidebar" aria-label="Điều hướng quản trị">
          <p className="dd-admin-sidebar-title" role="status">Khu vực quản trị DevDiary</p>
          <ul className="dd-admin-nav">
            {adminLinks.map(route => (
              <li key={route.path}>
                <Link to={route.path}
                  className={route.path === activePath ? 'active' : ''}
                  aria-current={route.path === activePath ? 'page' : undefined}>
                  {route.label}
                </Link>
              </li>
            ))}
          </ul>
        </aside>
        <main className="main-content dd-admin-main">
          {children}
        </main>
      </div>
      <Footer />
    </div>
  );
}

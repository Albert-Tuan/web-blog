import { useAuth } from '../../auth/AuthContext';
import { useActivePath } from '../../shared/useActivePath';
import AdminNav from '../AdminNav';
import Header from '../Header';

// Layout quản trị: menu riêng ở cột trái, chỉ hiện với Admin. Trên điện thoại menu nằm trong nút Menu.
export default function AdminLayout({ children }) {
  const { user } = useAuth();
  const isActive = useActivePath();
  return (
    <div className="dd-layout dd-layout-admin">
      <Header admin />
      <div className="admin-shell">
        {user?.role === 'Admin' && (
          <nav className="admin-sidebar" aria-label="Menu quản trị">
            <ul><AdminNav isActive={isActive} /></ul>
          </nav>
        )}
        <main className="main-content">
          <div className="container">{children}</div>
        </main>
      </div>
    </div>
  );
}

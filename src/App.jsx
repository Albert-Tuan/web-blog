import { useEffect } from 'react';
import { BrowserRouter, Routes, Route, Link } from 'react-router-dom';
import RequireAuth from './auth/RequireAuth';
import SiteLayout from './components/layouts/SiteLayout';
import AdminLayout from './components/layouts/AdminLayout';
import ScrollToTop from './components/ScrollToTop';
import { routeManifest, duplicatePaths } from './shared/routes';
import './index.css';
import './modern.css';

function NotFound() {
  return (
    <main className="main-content">
      <div className="container text-center">
        <h1>404 - Trang không tìm thấy</h1>
        <p>Trang bạn đang tìm kiếm không tồn tại.</p>
        <Link to="/">← Quay về trang chủ</Link>
      </div>
    </main>
  );
}

// Bọc theo access: member/admin qua RequireAuth (admin=true khi access === 'admin'),
// public giữ nguyên. Không bọc hai lần vì manifest không tự bọc guard.
function Guarded({ access, children }) {
  if (access === 'member' || access === 'admin') {
    return <RequireAuth admin={access === 'admin'}>{children}</RequireAuth>;
  }
  return children;
}

// Layout theo route: admin cho layout === 'admin', còn lại là site (trang /admin/login sau này vẫn dùng site).
function Wrap({ layout, children }) {
  return layout === 'admin' ? <AdminLayout>{children}</AdminLayout> : <SiteLayout>{children}</SiteLayout>;
}

function App() {
  // Cảnh báo sớm khi hai module cùng khai báo một path; không chặn chạy ở F0.
  useEffect(() => {
    const duplicates = duplicatePaths();
    if (duplicates.length > 0) console.warn('Route manifest trùng path:', duplicates.join(', '));
  }, []);

  return (
    <BrowserRouter>
      <ScrollToTop />
      <Routes>
        {routeManifest.map(route => {
          const { path, Component, element, onlyAdmin } = route;
          const content = element ?? <Component onlyAdmin={onlyAdmin} />;
          return (
            <Route
              key={path}
              path={path}
              element={<Wrap key={path} layout={route.layout}><Guarded access={route.access}>{content}</Guarded></Wrap>}
            />
          );
        })}
        {/* 404 luôn đặt cuối cùng sau mọi manifest. */}
        <Route path="*" element={<SiteLayout><NotFound /></SiteLayout>} />
      </Routes>
    </BrowserRouter>
  );
}

export default App;

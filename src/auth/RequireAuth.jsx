import { Navigate, useLocation } from 'react-router-dom';
import { useAuth } from './AuthContext';
import ApiStatus from '../components/ApiStatus';

// admin=true: chỉ cho qua khi người dùng đã xác thực có role Admin.
// Thiếu quyền thì hiện 403 tại chỗ, không lặp vòng chuyển trang về login.
export default function RequireAuth({ children, admin = false }) {
  const { status, error, backgroundError, refresh, isAuthenticated, user } = useAuth();
  const location = useLocation();
  if (status === 'loading' || status === 'error') return (
    <main className="main-content"><div className="container">
      <ApiStatus loading={status === 'loading'} error={error} retry={refresh} />
    </div></main>
  );
  // Guest: route member → /login, route admin → /admin/login (giữ location.state.from).
  if (!isAuthenticated) return <Navigate to={admin ? "/admin/login" : "/login"} replace state={{ from: location.pathname + location.search }} />;
  if (admin && user?.role !== 'Admin') return (
    <main className="main-content"><div className="container">
      <div role="alert" className="api-error">
        <h1>403 – Không có quyền</h1>
        <p>Tài khoản của bạn không có quyền quản trị.</p>
      </div>
    </div></main>
  );
  return <>
    {backgroundError && <div className="container"><p role="alert" className="api-error">{backgroundError} <button type="button" className="dd-link-button" onClick={() => refresh(true)}>Thử lại</button></p></div>}
    {children}
  </>;
}

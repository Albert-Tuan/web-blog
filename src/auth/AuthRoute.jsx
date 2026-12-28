import { useLocation } from 'react-router-dom';
import AuthPage from '../pages/AuthPage';

// Một component ổn định cho /login, /register và /admin/login; mode suy ra từ location.
// Khai báo ngoài render để React không coi là type mới mỗi lần render (form giữ state khi đổi trạng thái).
export default function AuthRoute() {
  const { pathname } = useLocation();
  const mode = pathname === '/register' ? 'register' : pathname === '/admin/login' ? 'admin' : 'login';
  return <AuthPage mode={mode} />;
}

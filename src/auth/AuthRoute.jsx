import { useLocation } from 'react-router-dom';
import AuthPage from '../pages/AuthPage';

// Một component ổn định cho cả /login và /register; mode suy ra từ location.
// Khai báo ngoài render để React không coi là type mới mỗi lần render (form giữ state khi đổi trạng thái).
export default function AuthRoute() {
  const { pathname } = useLocation();
  return <AuthPage mode={pathname === '/register' ? 'register' : 'login'} />;
}

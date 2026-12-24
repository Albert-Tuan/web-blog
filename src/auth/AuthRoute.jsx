import { useMatch } from 'react-router-dom';
import AuthPage from '../pages/AuthPage';

// Một component ổn định cho cả /login và /register; mode suy ra từ location.
// Khai báo ngoài render để React không coi là type mới mỗi lần render (form giữ state khi đổi trạng thái).
export default function AuthRoute() {
  const registering = useMatch('/register');
  return <AuthPage mode={registering ? 'register' : 'login'} />;
}

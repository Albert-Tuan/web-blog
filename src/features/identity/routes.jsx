import AuthPage from '../../pages/AuthPage';
import Account from '../../pages/Account';
import RequireAuth from '../../auth/RequireAuth';

// Manifest của TV1. TV2 đọc mảng này trong App.jsx thay cho khai báo cứng.
// access: public | member | admin · layout: site | admin · nav: main | account | admin | none
export const routes = [
  { path: '/login', Component: () => <AuthPage mode="login" />, access: 'public', layout: 'site', label: 'Đăng nhập', nav: 'none', order: 10 },
  { path: '/register', Component: () => <AuthPage mode="register" />, access: 'public', layout: 'site', label: 'Đăng ký', nav: 'none', order: 20 },
  { path: '/account', Component: () => <RequireAuth><Account /></RequireAuth>, access: 'member', layout: 'site', label: 'Tài khoản', nav: 'account', order: 10 },
];

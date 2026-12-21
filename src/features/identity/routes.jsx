import AuthPage from '../../pages/AuthPage';
import Account from '../../pages/Account';

// Manifest của TV1. TV2 đọc mảng này trong App.jsx thay cho khai báo cứng.
// access: public | member | admin · layout: site | admin · nav: main | account | admin | none
// TV2 là bên bọc route theo access bằng <RequireAuth admin={access === 'admin'}>;
// ở đây không tự bọc thêm để tránh hai lớp guard chồng nhau khi collector hoạt động.
export const routes = [
  { path: '/login', Component: () => <AuthPage mode="login" />, access: 'public', layout: 'site', label: 'Đăng nhập', nav: 'none', order: 10 },
  { path: '/register', Component: () => <AuthPage mode="register" />, access: 'public', layout: 'site', label: 'Đăng ký', nav: 'none', order: 20 },
  { path: '/account', Component: Account, access: 'member', layout: 'site', label: 'Tài khoản', nav: 'account', order: 10 },
];

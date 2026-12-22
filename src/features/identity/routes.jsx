import AuthPage from '../../pages/AuthPage';
import Account from '../../pages/Account';

// Manifest của TV1. TV2 đọc mảng này trong App.jsx thay cho khai báo cứng.
// access: public | member | admin · layout: site | admin · nav: main | account | admin | none
// TV2 là bên bọc route theo access bằng <RequireAuth admin={access === 'admin'}>;
// ở đây không tự bọc thêm để tránh hai lớp guard chồng nhau khi collector hoạt động.
// `element` dùng khi trang cần props (AuthPage nhận mode); ngược lại dùng `Component`.
export const routes = [
  { path: '/login', element: <AuthPage mode="login" />, access: 'public', layout: 'site', label: 'Đăng nhập', nav: 'none', order: 10 },
  { path: '/register', element: <AuthPage mode="register" />, access: 'public', layout: 'site', label: 'Đăng ký', nav: 'none', order: 20 },
  { path: '/account', Component: Account, access: 'member', layout: 'site', label: 'Tài khoản', nav: 'account', order: 10 },
];

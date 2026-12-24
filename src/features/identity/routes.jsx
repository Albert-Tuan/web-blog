import AuthRoute from '../../auth/AuthRoute';
import VerifyEmail from '../../pages/VerifyEmail';
import Account from '../../pages/Account';

// Manifest của TV1. Contract v1.2 dùng `Component`; TV2 bọc guard theo access.
export const routes = [
  { path: '/login', Component: AuthRoute, access: 'public', layout: 'site', label: 'Đăng nhập', nav: 'none', order: 10 },
  { path: '/register', Component: AuthRoute, access: 'public', layout: 'site', label: 'Đăng ký', nav: 'none', order: 20 },
  { path: '/verify-email', Component: VerifyEmail, access: 'public', layout: 'site', label: 'Xác minh email', nav: 'none', order: 25 },
  { path: '/admin/login', Component: AuthRoute, access: 'public', layout: 'site', label: 'Đăng nhập quản trị', nav: 'none', order: 30 },
  { path: '/account', Component: Account, access: 'member', layout: 'site', label: 'Tài khoản', nav: 'account', order: 10 },
];

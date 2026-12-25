import AuthRoute from '../../auth/AuthRoute';
import VerifyEmail from '../../pages/VerifyEmail';
import Account from '../../pages/Account';
import AdminUsersPage from '../../pages/AdminUsersPage';
import AdminRolesPage from '../../pages/AdminRolesPage';
import './AdminAccountUI.css';
// Chỉ TV1 khai báo, TV2 không import trực tiếp.

// Manifest của TV1. Contract v1.2 dùng `Component`; TV2 bọc guard theo access.
export const routes = [
  { path: '/login', Component: AuthRoute, access: 'public', layout: 'site', label: 'Đăng nhập', nav: 'none', order: 10 },
  { path: '/register', Component: AuthRoute, access: 'public', layout: 'site', label: 'Đăng ký', nav: 'none', order: 20 },
  { path: '/verify-email', Component: VerifyEmail, access: 'public', layout: 'site', label: 'Xác minh email', nav: 'none', order: 25 },
  { path: '/admin/login', Component: AuthRoute, access: 'public', layout: 'site', label: 'Đăng nhập quản trị', nav: 'none', order: 30 },
  { path: '/account', Component: Account, access: 'member', layout: 'site', label: 'Tài khoản', nav: 'account', order: 10 },
  { path: '/admin/users', Component: AdminUsersPage, access: 'admin', layout: 'admin', label: 'Người dùng', nav: 'admin', order: 10 },
  { path: '/admin/admins', Component: AdminUsersPage, onlyAdmin: true, access: 'admin', layout: 'admin', label: 'Admin', nav: 'admin', order: 11 },
  { path: '/admin/roles', Component: AdminRolesPage, access: 'admin', layout: 'admin', label: 'Vai trò', nav: 'admin', order: 12 },
];

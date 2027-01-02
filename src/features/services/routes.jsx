import About from '../../pages/About';
import Contact from '../../pages/Contact';
import Privacy from '../../pages/Privacy';
import AccountPaymentsPage from './AccountPaymentsPage';
import AdminContactsPage from './AdminContactsPage';
import AdminPaymentsPage from './AdminPaymentsPage';
import DashboardPage from './DashboardPage';
import PaymentResultPage from './PaymentResultPage';
import PremiumPage from './PremiumPage';

// Manifest của TV3. TV2 đọc mảng này trong App.jsx thay cho khai báo cứng.
// access: public | member | admin · layout: site | admin · nav: main | account | admin | none
export const routes = [
  { path: '/about', Component: About, access: 'public', layout: 'site', label: 'Giới thiệu', nav: 'main', order: 40 },
  { path: '/contact', Component: Contact, access: 'public', layout: 'site', label: 'Liên hệ', nav: 'main', order: 50 },
  { path: '/privacy', Component: Privacy, access: 'public', layout: 'site', label: 'Chính sách riêng tư', nav: 'none', order: 55 },
  { path: '/premium', Component: PremiumPage, access: 'public', layout: 'site', label: 'Premium', nav: 'main', order: 60 },
  { path: '/payment/result', Component: PaymentResultPage, access: 'public', layout: 'site', label: 'Kết quả thanh toán', nav: 'none', order: 61 },
  { path: '/account/payments', Component: AccountPaymentsPage, access: 'member', layout: 'site', label: 'Giao dịch', nav: 'account', order: 40 },
  { path: '/admin', Component: DashboardPage, access: 'admin', layout: 'admin', label: 'Tổng quan', nav: 'admin', order: 1 },
  { path: '/admin/payments', Component: AdminPaymentsPage, access: 'admin', layout: 'admin', label: 'Giao dịch', nav: 'admin', group: 'Dịch vụ', order: 40 },
  { path: '/admin/contacts', Component: AdminContactsPage, access: 'admin', layout: 'admin', label: 'Liên hệ', nav: 'admin', group: 'Dịch vụ', order: 41 },
];

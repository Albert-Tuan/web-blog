import About from '../../pages/About';
import Contact from '../../pages/Contact';
import AdminContactsPage from './AdminContactsPage';

// Manifest của TV3. TV2 đọc mảng này trong App.jsx thay cho khai báo cứng.
// access: public | member | admin · layout: site | admin · nav: main | account | admin | none
// S1 có /contact và /admin/contacts; Premium và thanh toán thuộc S2–S4.
export const routes = [
  { path: '/about', Component: About, access: 'public', layout: 'site', label: 'Giới thiệu', nav: 'main', order: 40 },
  { path: '/contact', Component: Contact, access: 'public', layout: 'site', label: 'Liên hệ', nav: 'main', order: 50 },
  { path: '/admin/contacts', Component: AdminContactsPage, access: 'admin', layout: 'admin', label: 'Liên hệ', nav: 'admin', order: 41 },
];

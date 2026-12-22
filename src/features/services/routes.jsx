import About from '../../pages/About';
import Contact from '../../pages/Contact';

// Manifest của TV3. TV2 đọc mảng này trong App.jsx thay cho khai báo cứng.
// access: public | member | admin · layout: site | admin · nav: main | account | admin | none
// F0 trỏ tới hai trang hiện có (/about, /contact); trang nghiệp vụ mới thuộc S1–S4.
export const routes = [
  { path: '/about', Component: About, access: 'public', layout: 'site', label: 'Giới thiệu', nav: 'main', order: 40 },
  { path: '/contact', Component: Contact, access: 'public', layout: 'site', label: 'Liên hệ', nav: 'main', order: 50 },
];

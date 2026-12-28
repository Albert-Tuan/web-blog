import Home from '../../pages/Home';
import Blog from '../../pages/Blog';
import PostDetail from '../../pages/PostDetail';
import PostEditor from '../../pages/PostEditor';
import Tags from '../../pages/Tags';

// Manifest của Blog (TV2). App.jsx đọc mảng này cùng manifest Identity/Services.
// access: public | member | admin · layout: site | admin · nav: main | account | admin | none
// Không tự bọc RequireAuth ở đây; collector bọc theo access để tránh hai lớp guard.
// Trang placeholder chỉ hiển thị "Chưa tích hợp", không báo thành công cho tác vụ chưa làm.
export const routes = [
  { path: '/', Component: Home, access: 'public', layout: 'site', label: 'Trang chủ', nav: 'main', order: 1 },
  { path: '/blog', Component: Blog, access: 'public', layout: 'site', label: 'Bài viết', nav: 'main', order: 10 },
  { path: '/tags', Component: Tags, access: 'public', layout: 'site', label: 'Tags', nav: 'main', order: 12 },
  { path: '/blog/:id', Component: PostDetail, access: 'public', layout: 'site', label: 'Chi tiết bài', nav: 'none', order: 11 },
  { path: '/blog/new', Component: PostEditor, access: 'member', layout: 'site', label: 'Viết bài', nav: 'account', order: 20 },
  { path: '/blog/:id/edit', Component: PostEditor, access: 'member', layout: 'site', label: 'Sửa bài', nav: 'none', order: 21 },
];

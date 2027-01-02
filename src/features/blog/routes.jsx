import Home from '../../pages/Home';
import Blog from '../../pages/Blog';
import PostDetail from '../../pages/PostDetail';
import PostEditor from '../../pages/PostEditor';
import Tags from '../../pages/Tags';
import CategoriesPage from './CategoriesPage';
import AccountPostsPage from './AccountPostsPage';
import AdminPostsPage from './AdminPostsPage';
import AdminCategoriesPage from './AdminCategoriesPage';
import AdminCommentsPage from './AdminCommentsPage';
import './BlogUI.css';

// Manifest của Blog (TV2). App.jsx đọc mảng này cùng manifest Identity/Services.
// access: public | member | admin · layout: site | admin · nav: main | account | admin | none
// Không tự bọc RequireAuth ở đây; collector bọc theo access để tránh hai lớp guard.
export const routes = [
  { path: '/', Component: Home, access: 'public', layout: 'site', label: 'Trang chủ', nav: 'main', order: 1 },
  { path: '/blog', Component: Blog, access: 'public', layout: 'site', label: 'Bài viết', nav: 'main', order: 10 },
  { path: '/categories', Component: CategoriesPage, access: 'public', layout: 'site', label: 'Danh mục', nav: 'main', order: 11 },
  { path: '/tags', Component: Tags, access: 'public', layout: 'site', label: 'Tags', nav: 'main', order: 12 },
  { path: '/blog/:id', Component: PostDetail, access: 'public', layout: 'site', label: 'Chi tiết bài', nav: 'none', order: 11 },
  { path: '/blog/new', Component: PostEditor, access: 'member', layout: 'site', label: 'Viết bài', nav: 'account', order: 20 },
  { path: '/blog/:id/edit', Component: PostEditor, access: 'member', layout: 'site', label: 'Sửa bài', nav: 'none', order: 21 },
  { path: '/account/posts', Component: AccountPostsPage, access: 'member', layout: 'site', label: 'Bài viết của tôi', nav: 'account', order: 30 },
  { path: '/admin/posts', Component: AdminPostsPage, access: 'admin', layout: 'admin', label: 'Bài viết', nav: 'admin', group: 'Nội dung', order: 30 },
  { path: '/admin/categories', Component: AdminCategoriesPage, access: 'admin', layout: 'admin', label: 'Danh mục', nav: 'admin', group: 'Nội dung', order: 31 },
  { path: '/admin/comments', Component: AdminCommentsPage, access: 'admin', layout: 'admin', label: 'Bình luận', nav: 'admin', group: 'Nội dung', order: 32 },
];

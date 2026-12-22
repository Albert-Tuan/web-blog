import { routes as identityRoutes } from '../features/identity/routes';
import { routes as blogRoutes } from '../features/blog/routes';
import { routes as servicesRoutes } from '../features/services/routes';

// Gom manifest của ba module. Mỗi module export named `routes` là mảng object:
// { path, Component, access, layout, label, nav, order }.
// Thứ tự ghép cố định (Identity, Blog, Services) rồi sắp theo order tăng dần và path.
const modules = [identityRoutes, blogRoutes, servicesRoutes];

const byOrder = (a, b) => (a.order ?? 0) - (b.order ?? 0) || a.path.localeCompare(b.path);

export const routeManifest = modules
  .flat()
  .slice()
  .sort(byOrder);

// Kiểm tra path trùng giữa các module. Không ném lỗi để App vẫn chạy được khi một module
// (ví dụ Services) chưa có manifest; chỉ trả danh sách để báo ở console khi phát triển.
export function duplicatePaths(routes = routeManifest) {
  const seen = new Set();
  const duplicates = new Set();
  for (const route of routes) {
    if (seen.has(route.path)) duplicates.add(route.path);
    seen.add(route.path);
  }
  return [...duplicates];
}

export function routesFor(nav) {
  return routeManifest.filter(route => route.nav === nav);
}

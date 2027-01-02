import { useLocation } from 'react-router-dom';
import { routeManifest } from './routes';

// /admin/posts khớp cả "/admin" lẫn "/admin/posts": chỉ sáng mục khớp dài nhất.
export function useActivePath() {
  const { pathname } = useLocation();
  const active = routeManifest
    .filter(route => route.nav)
    .map(route => route.path)
    .filter(path => pathname === path || (path !== '/' && pathname.startsWith(`${path}/`)))
    .sort((a, b) => b.length - a.length)[0];
  return path => path === active;
}

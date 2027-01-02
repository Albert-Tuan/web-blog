import { Link } from 'react-router-dom';
import { routesFor } from '../shared/routes';

const GROUPS = ['Nội dung', 'Người dùng', 'Dịch vụ'];

// Menu quản trị lấy từ manifest, chia nhóm theo `group` của từng route.
// Dùng chung cho cột trái (máy tính) và ngăn Menu (điện thoại).
export default function AdminNav({ isActive, onSelect }) {
  const routes = routesFor('admin');
  const item = route => (
    <li key={route.path} className="nav-admin-item">
      <Link to={route.path} onClick={onSelect} className={isActive(route.path) ? 'active' : ''}
        aria-current={isActive(route.path) ? 'page' : undefined}>
        {route.label}
      </Link>
    </li>
  );

  return (
    <>
      {routes.filter(route => !route.group).map(item)}
      {GROUPS.map(group => (
        <li key={group} className="nav-admin-group">
          <span>{group}</span>
          <ul>{routes.filter(route => route.group === group).map(item)}</ul>
        </li>
      ))}
    </>
  );
}

import { useCallback, useEffect, useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { adminApi } from '../api/admin';
import { apiError } from '../api/client';
import { AsyncState, ListToolbar, Pagination } from '../shared';

const ROLE_ALLOWED = ['search', 'code', 'sort', 'page', 'pageSize'];
const ROLE_SORTS = [
  { value: 'code|asc', label: 'Mã A–Z' },
  { value: 'code|desc', label: 'Mã Z–A' },
  { value: 'memberCount|asc', label: 'Ít thành viên trước' },
  { value: 'memberCount|desc', label: 'Nhiều thành viên trước' },
];
const ROLE_FILTERS = [
  { key: 'code', label: 'Mã vai trò', options: [{ value: 'User', label: 'User' }, { value: 'Admin', label: 'Admin' }] },
];

function toApiParams(query) {
  const request = { page: query.page || '1', pageSize: query.pageSize || '10' };
  if (query.search) request.search = query.search.trim();
  if (query.code) request.code = query.code;
  if (query.sort) {
    const [sortBy, sortOrder] = query.sort.split('|');
    if (sortBy && sortOrder) { request.sortBy = sortBy; request.sortOrder = sortOrder; }
  }
  return request;
}

export default function AdminRolesPage() {
  const [data, setData] = useState(null);
  const [error, setError] = useState('');
  const clearError = useCallback(() => setError(''), []);
  const [params, setParams] = useSearchParams();
  const query = {};
  for (const key of ROLE_ALLOWED) {
    const value = params.get(key);
    if (value) query[key] = value;
  }
  const setQuery = useCallback(patch => {
    clearError();
    const next = new URLSearchParams(params);
    if (patch.reset) {
      for (const key of ROLE_ALLOWED) next.delete(key);
      setParams(next, { replace: true });
      return;
    }
    for (const [key, value] of Object.entries(patch)) {
      if (key === 'sort') continue;
      if (!value) next.delete(key);
      else next.set(key, typeof value === 'string' && key === 'search' ? value.trim() : String(value));
    }
    if (Object.keys(patch).some(key => key !== 'page')) next.delete('page');
    setParams(next, { replace: true });
  }, [params, setParams, clearError]);

  const [epoch, setEpoch] = useState(0);
  const requestKey = JSON.stringify(toApiParams(query));

  useEffect(() => {
    const controller = new AbortController();
    adminApi.roles(JSON.parse(requestKey), { signal: controller.signal })
      .then(result => {
        if (controller.signal.aborted) return;
        setData(result);
        clearError();
        if (result.totalPages > 0 && result.page > result.totalPages) setQuery({ page: String(result.totalPages) });
      })
      .catch(err => { if (!controller.signal.aborted) setError(apiError(err)); });
    return () => controller.abort();
  }, [requestKey, epoch, setQuery, clearError]);

  return (
    <section className="dd-panel" aria-label="Quản lý vai trò">
      <h1>Vai trò hệ thống</h1>
      <p>Chỉ có hai vai trò cố định User và Admin. Xem thành viên bằng liên kết tới danh sách người dùng đã lọc theo vai trò.</p>
      <ListToolbar query={query} onChange={setQuery} sorts={ROLE_SORTS} filters={ROLE_FILTERS} />
      <AsyncState loading={!data && !error} error={error} empty={data?.totalItems === 0}
        onRetry={() => { setError(''); setEpoch(value => value + 1); }}>
        <div className="dd-table-wrap">
          <table className="dd-table">
            <thead><tr><th>Mã</th><th>Mô tả</th><th>Hệ thống</th><th>Số thành viên</th><th>Thao tác</th></tr></thead>
            <tbody>
              {data?.items.map(role => (
                <tr key={role.id}>
                  <td><span className="dd-badge">{role.code}</span></td>
                  <td>{role.description}</td>
                  <td>{role.isSystem ? 'Cố định' : 'Tùy chỉnh'}</td>
                  <td>{role.memberCount}</td>
                  <td><Link className="dd-btn dd-btn-ghost" to={`/admin/users?role=${role.code}&page=1`}>Xem thành viên</Link></td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
        <Pagination page={data?.page} pageSize={data?.pageSize} totalItems={data?.totalItems}
          totalPages={data?.totalPages} onPage={page => setQuery({ page: String(page) })} />
      </AsyncState>
    </section>
  );
}

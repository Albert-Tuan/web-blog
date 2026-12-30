import { useCallback, useEffect, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { apiError } from '../../api/client';
import { AsyncState, ListToolbar, Pagination } from '../../shared';
import { servicesApi } from './api';
import ContactDialog from './ContactDialog';
import { STATUS_LABELS } from './contactStatus';

const QUERY_KEYS = ['search', 'status', 'fromDate', 'toDate', 'sort', 'page'];
const FILTERS = [
  { key: 'status', label: 'Trạng thái', options: Object.entries(STATUS_LABELS).map(([value, label]) => ({ value, label })) },
];
const SORTS = [
  { value: 'createdAt|desc', label: 'Mới nhất trước' },
  { value: 'createdAt|asc', label: 'Cũ nhất trước' },
  { value: 'name|asc', label: 'Tên A–Z' },
  { value: 'name|desc', label: 'Tên Z–A' },
  { value: 'status|asc', label: 'Trạng thái: mới trước' },
  { value: 'status|desc', label: 'Trạng thái: đã xử lý trước' },
];

// Đổi query trên URL thành tham số API: sort "name|asc" tách thành sortBy và sortOrder.
function toApiParams({ sort, ...query }) {
  const [sortBy, sortOrder] = (sort || 'createdAt|desc').split('|');
  return { ...query, sortBy, sortOrder, pageSize: 10 };
}

export default function AdminContactsPage() {
  const [params, setParams] = useSearchParams();
  const [data, setData] = useState(null);
  const [error, setError] = useState('');
  const [reload, setReload] = useState(0);
  const [selectedId, setSelectedId] = useState(null);

  // URL là nơi giữ bộ lọc, nhờ vậy tải lại trang hoặc bấm Back vẫn đúng.
  const query = {};
  for (const key of QUERY_KEYS) {
    if (params.get(key)) query[key] = params.get(key);
  }
  const requestKey = JSON.stringify(toApiParams(query));

  const setQuery = useCallback((patch) => {
    setParams(current => {
      const next = new URLSearchParams(current);
      for (const key of QUERY_KEYS) {
        if (patch.reset) next.delete(key);
        else if (key in patch) {
          if (patch[key]) next.set(key, patch[key]);
          else next.delete(key);
        }
      }
      // Đổi điều kiện lọc thì quay về trang 1.
      if (!('page' in patch)) next.delete('page');
      return next;
    }, { replace: !('page' in patch) });
  }, [setParams]);

  useEffect(() => {
    const controller = new AbortController();
    // Chờ 300ms để không gọi API sau mỗi phím gõ; hủy request cũ khi query đổi.
    const timer = setTimeout(async () => {
      try {
        const result = await servicesApi.contacts(JSON.parse(requestKey), { signal: controller.signal });
        setData(result);
        setError('');
        if (result.totalPages > 0 && result.page > result.totalPages) setQuery({ page: String(result.totalPages) });
      } catch (err) {
        if (!controller.signal.aborted) setError(apiError(err));
      }
    }, 300);
    return () => { clearTimeout(timer); controller.abort(); };
  }, [requestKey, reload, setQuery]);

  const refresh = useCallback(() => setReload(value => value + 1), []);
  const closeDialog = useCallback(() => setSelectedId(null), []);

  return (
    <section className="dd-panel" aria-label="Quản lý liên hệ">
      <h1>Liên hệ</h1>
      <ListToolbar query={query} onChange={setQuery} filters={FILTERS} sorts={SORTS} />
      <div className="dd-toolbar">
        <label className="dd-field">
          <span>Từ ngày (UTC)</span>
          <input type="date" value={query.fromDate ?? ''} max={query.toDate}
            onChange={event => setQuery({ fromDate: event.target.value })} />
        </label>
        <label className="dd-field">
          <span>Đến ngày (UTC)</span>
          <input type="date" value={query.toDate ?? ''} min={query.fromDate}
            onChange={event => setQuery({ toDate: event.target.value })} />
        </label>
      </div>

      <AsyncState loading={!data && !error} error={error} empty={data?.totalItems === 0}
        onRetry={() => { setError(''); setData(null); refresh(); }}>
        <div className="dd-table-wrap">
          <table className="dd-table">
            <thead>
              <tr><th>Mã</th><th>Người gửi</th><th>Chủ đề</th><th>Trạng thái</th><th>Ngày gửi</th><th>Thao tác</th></tr>
            </thead>
            <tbody>
              {data?.items.map(contact => (
                <tr key={contact.id}>
                  <td>#{contact.id}</td>
                  <td>{contact.name}<br />{contact.email}</td>
                  <td>{contact.subject}</td>
                  <td><span className="dd-badge">{STATUS_LABELS[contact.status]}</span></td>
                  <td>{new Date(contact.createdAt).toLocaleString('vi-VN')}</td>
                  <td>
                    <button type="button" className="dd-btn dd-btn-ghost" onClick={() => setSelectedId(contact.id)}>
                      Xem
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
        <Pagination page={data?.page} pageSize={data?.pageSize} totalItems={data?.totalItems}
          totalPages={data?.totalPages} onPage={page => setQuery({ page: String(page) })} />
      </AsyncState>

      {selectedId && <ContactDialog key={selectedId} id={selectedId} onClose={closeDialog} onUpdated={refresh} />}
    </section>
  );
}

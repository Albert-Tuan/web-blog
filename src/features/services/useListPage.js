import { useCallback, useEffect, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { apiError } from '../../api/client';

const QUERY_KEYS = ['search', 'status', 'fromDate', 'toDate', 'sort', 'page'];

// Đổi query trên URL thành tham số API: sort "name|asc" tách thành sortBy và sortOrder.
function toApiParams({ sort, ...query }) {
  const [sortBy, sortOrder] = (sort || 'createdAt|desc').split('|');
  return { ...query, sortBy, sortOrder, pageSize: 10 };
}

// Dùng chung cho các trang danh sách: giữ bộ lọc trên URL, gọi API và trả dữ liệu.
// load phải là hàm cố định (khai báo ngoài component hoặc trong servicesApi).
export default function useListPage(load) {
  const [params, setParams] = useSearchParams();
  const [data, setData] = useState(null);
  const [error, setError] = useState('');
  const [reload, setReload] = useState(0);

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
        const result = await load(JSON.parse(requestKey), { signal: controller.signal });
        setData(result);
        setError('');
        if (result.totalPages > 0 && result.page > result.totalPages) setQuery({ page: String(result.totalPages) });
      } catch (err) {
        if (!controller.signal.aborted) setError(apiError(err));
      }
    }, 300);
    return () => { clearTimeout(timer); controller.abort(); };
  }, [load, requestKey, reload, setQuery]);

  const refresh = useCallback(() => setReload(value => value + 1), []);
  const retry = () => { setError(''); setData(null); refresh(); };

  return { query, setQuery, data, error, refresh, retry };
}

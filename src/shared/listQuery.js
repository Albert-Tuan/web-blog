// Logic URL query dùng chung cho các trang danh sách quản trị (Users/Admins/Roles).
// Mọi tham số sort/filter/search/page/pageSize được đọc và ghi qua một bộ lọc whitelist,
// đồng bộ với URL để reload, back/forward và reset không làm mất sort.
import { useCallback, useMemo } from 'react';
import { useSearchParams } from 'react-router-dom';

export function useListQuery(allowed, onQueryChange) {
  const [params, setParams] = useSearchParams();
  const query = useMemo(() => {
    const out = {};
    for (const key of allowed) {
      const value = params.get(key);
      if (value !== null && value !== '') out[key] = key === 'search' ? value.trim() : value;
    }
    return out;
  }, [params, allowed]);

  const setQuery = useCallback(patch => {
    onQueryChange?.();
    const next = new URLSearchParams(params);
    if (patch.reset) {
      for (const key of allowed) next.delete(key);
      setParams(next, { replace: true });
      return;
    }
    for (const [key, value] of Object.entries(patch)) {
      const target = key === 'sort' ? 'sort' : key;
      if (key === 'sort') {
        next.delete('sortBy');
        next.delete('sortOrder');
      }
      if (value === '' || value === undefined || value === null) next.delete(target);
      else next.set(target, typeof value === 'string' && key === 'search' ? value.trim() : String(value));
    }
    // Đổi filter/search/sort/pageSize quay về trang 1.
    if (Object.keys(patch).some(key => key !== 'page')) next.delete('page');
    setParams(next, { replace: true });
  }, [params, setParams, allowed, onQueryChange]);

  return [query, setQuery];
}

// Chuyển sort dạng "sortBy|sortOrder" trong URL thành cặp tham số của backend.
export function sortParams(sort, target) {
  if (sort) {
    const [sortBy, sortOrder] = sort.split('|');
    if (sortBy && sortOrder) {
      target.sortBy = sortBy;
      target.sortOrder = sortOrder;
    }
  }
  return target;
}

// Chuẩn hóa payload boolean có nguồn gốc từ <select> (chuỗi "true"/"false")
// thành boolean thật trước khi gửi API; không dùng Boolean("false").
export function parseBoolean(value) {
  return value === true || value === 'true';
}

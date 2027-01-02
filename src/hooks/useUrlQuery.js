import { useCallback, useMemo } from 'react';
import { useSearchParams } from 'react-router-dom';

/**
 * Đồng bộ query tìm kiếm, lọc, sắp xếp và phân trang với URL để hỗ trợ reload và Back/Forward.
 * - Đổi search/filter/sort/pageSize tự đưa về trang 1.
 * - Debounce ô search nằm tập trung ở ListToolbar; hook này ghi thẳng thay đổi lên URL.
 */
export function useUrlQuery(allowedKeys, defaultSort) {
  const [params, setParams] = useSearchParams();
  const urlSearch = params.get('search') ?? '';

  const query = useMemo(() => {
    const out = {};
    for (const key of allowedKeys) {
      const value = params.get(key);
      if (value !== null && value !== '') out[key] = value;
    }
    const sortBy = params.get('sortBy');
    const sortOrder = params.get('sortOrder');
    if (sortBy && sortOrder) out.sort = `${sortBy}|${sortOrder}`;
    else if (params.get('sort')) out.sort = params.get('sort');
    else if (defaultSort) out.sort = defaultSort;

    return { ...out, search: urlSearch };
  }, [params, allowedKeys, defaultSort, urlSearch]);

  const apiParams = useMemo(() => {
    const result = {
      page: params.get('page') || '1',
      pageSize: params.get('pageSize') || '10',
    };
    const search = urlSearch.trim();
    if (search) result.search = search;

    const sortSpec = params.get('sort') || (
      params.get('sortBy') && params.get('sortOrder')
        ? `${params.get('sortBy')}|${params.get('sortOrder')}`
        : defaultSort
    );
    if (sortSpec) {
      const [sortBy, sortOrder] = sortSpec.split('|');
      if (sortBy && sortOrder) {
        result.sortBy = sortBy;
        result.sortOrder = sortOrder;
      }
    }

    for (const key of allowedKeys) {
      if (key === 'page' || key === 'pageSize' || key === 'search' || key === 'sort' || key === 'sortBy' || key === 'sortOrder') {
        continue;
      }
      const val = params.get(key);
      if (val !== null && val !== '') result[key] = val;
    }
    return result;
  }, [params, urlSearch, allowedKeys, defaultSort]);

  const onChange = useCallback((patch) => {
    setParams(prev => {
      const next = new URLSearchParams(prev);
      if (patch.reset) {
        for (const key of [...allowedKeys, 'sort', 'sortBy', 'sortOrder', 'page', 'pageSize', 'search']) {
          next.delete(key);
        }
        return next;
      }

      const entries = Object.entries(patch);
      for (const [key, value] of entries) {
        if (key === 'sort') continue;
        const normalized = typeof value === 'string' && key === 'search' ? value.trim() : value;
        if (normalized === '' || normalized === undefined || normalized === null) next.delete(key);
        else next.set(key, String(normalized));
      }

      if ('sort' in patch) {
        next.delete('sort');
        if (!('sortBy' in patch) && !('sortOrder' in patch)) {
          const [sortBy, sortOrder] = String(patch.sort || '').split('|');
          if (sortBy && sortOrder) {
            next.set('sortBy', sortBy);
            next.set('sortOrder', sortOrder);
          } else {
            next.delete('sortBy');
            next.delete('sortOrder');
          }
        }
      }

      if (entries.some(([key]) => key !== 'page')) {
        next.delete('page');
      }
      return next;
    });
  }, [allowedKeys, setParams]);

  const onPage = useCallback((page) => {
    setParams(prev => {
      const next = new URLSearchParams(prev);
      if (page <= 1) next.delete('page');
      else next.set('page', String(page));
      return next;
    });
  }, [setParams]);

  // page lấy từ URL để bấm trang liên tiếp không bị mất lượt khi dữ liệu chưa tải xong.
  return { query, apiParams, page: Number(apiParams.page) || 1, onChange, onPage, requestKey: JSON.stringify(apiParams) };
}

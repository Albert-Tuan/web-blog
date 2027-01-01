import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { useSearchParams } from 'react-router-dom';

/**
 * Đồng bộ query tìm kiếm, lọc, sắp xếp và phân trang với URL để hỗ trợ reload và Back/Forward.
 * - Đổi search/filter/sort/pageSize tự đưa về trang 1.
 * - Ô search được debounce 300ms trước khi ghi URL và gọi API; các control khác cập nhật tức thì.
 */
export function useUrlQuery(allowedKeys, defaultSort) {
  const [params, setParams] = useSearchParams();
  const urlSearch = params.get('search') ?? '';
  const [draftSearch, setDraftSearch] = useState(null);
  const timerRef = useRef(null);

  const searchInput = draftSearch && draftSearch.base === urlSearch ? draftSearch.value : urlSearch;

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

    return { ...out, search: searchInput };
  }, [params, allowedKeys, defaultSort, searchInput]);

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

  const commitPatch = useCallback((patch) => {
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
        if (value === '' || value === undefined || value === null) next.delete(key);
        else next.set(key, String(value));
      }

      if ('sort' in patch) next.delete('sort');

      if (entries.some(([key]) => key !== 'page')) {
        next.delete('page');
      }
      return next;
    });
  }, [allowedKeys, setParams]);

  const onChange = useCallback((patch) => {
    if (patch.reset) {
      if (timerRef.current) clearTimeout(timerRef.current);
      setDraftSearch(null);
      commitPatch({ reset: true });
      return;
    }

    if ('search' in patch && Object.keys(patch).length === 1) {
      const nextSearch = patch.search ?? '';
      setDraftSearch({ base: urlSearch, value: nextSearch });
      if (timerRef.current) clearTimeout(timerRef.current);
      timerRef.current = setTimeout(() => {
        commitPatch({ search: nextSearch.trim() || null });
      }, 300);
      return;
    }

    if (timerRef.current) clearTimeout(timerRef.current);
    commitPatch(patch);
  }, [commitPatch, urlSearch]);

  const onPage = useCallback((page) => {
    setParams(prev => {
      const next = new URLSearchParams(prev);
      if (page <= 1) next.delete('page');
      else next.set('page', String(page));
      return next;
    });
  }, [setParams]);

  useEffect(() => () => {
    if (timerRef.current) clearTimeout(timerRef.current);
  }, []);

  return { query, apiParams, onChange, onPage, requestKey: JSON.stringify(apiParams) };
}

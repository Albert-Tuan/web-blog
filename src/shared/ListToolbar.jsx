// Thanh công cụ danh sách dùng chung: ô tìm, các bộ lọc và sắp xếp.
// query: object giá trị hiện tại trên URL · onChange(patch): object các trường đổi.
// filters: [{ key, label, options?: [{ value, label }], type?: 'date'|'number'|'text', min?, placeholder? }]
// sorts: [{ value, label }].
// Chủ trang giữ query trên URL và tự gọi API; component này chỉ phát thay đổi.
import { useEffect, useState } from 'react';

export default function ListToolbar({ query = {}, onChange, filters = [], sorts = [] }) {
  const update = (key, value) => onChange?.({ [key]: value });
  // Giá trị ô tìm được giữ cục bộ trong lúc debounce 300ms để không mất dấu/chữ khi URL chưa cập nhật.
  // State giữ chính chuỗi người dùng gõ kèm khóa query để đồng bộ khi reset/điều hướng.
  const [draft, setDraft] = useState({ value: query.search ?? '', source: query.search ?? '' });
  const [filtersOpen, setFiltersOpen] = useState(false);
  const search = draft.source === (query.search ?? '') ? draft.value : (query.search ?? '');
  const sortValue = query.sort ?? (query.sortBy && query.sortOrder ? `${query.sortBy}|${query.sortOrder}` : (sorts[0]?.value ?? ''));

  // Debounce 300ms duy nhất trên chính giá trị ô tìm; hủy timer khi gõ tiếp hoặc unmount.
  useEffect(() => {
    if (search === (query.search ?? '')) return undefined;
    const timer = setTimeout(() => onChange?.({ search: search.trim() }), 300);
    return () => clearTimeout(timer);
  }, [search, query.search, onChange]);

  function reset() {
    setDraft({ value: '', source: '' });
    setFiltersOpen(false);
    onChange?.({ reset: true });
  }

  function changeSort(value) {
    const [sortBy, sortOrder] = (value || '|').split('|');
    onChange?.({ sort: value, sortBy: sortBy || undefined, sortOrder: sortOrder || undefined });
  }

  return (
    <form
      className="dd-toolbar"
      role="search"
      onSubmit={event => event.preventDefault()}
    >
      <label className="dd-field dd-field-search">
        <span>Tìm kiếm</span>
        <input
          type="search"
          name="search"
          value={search}
          maxLength={100}
          placeholder="Nhập từ khóa…"
          onChange={event => setDraft({ value: event.target.value, source: query.search ?? '' })}
        />
      </label>

      {(filters.length > 0 || sorts.length > 0) && (
        <button
          type="button"
          className="dd-btn dd-btn-ghost dd-filter-toggle"
          aria-expanded={filtersOpen}
          aria-controls="dd-toolbar-filters"
          onClick={() => setFiltersOpen(open => !open)}
        >
          {filtersOpen ? 'Ẩn bộ lọc' : 'Bộ lọc'}
        </button>
      )}

      <div id="dd-toolbar-filters" className={`dd-toolbar-filters${filtersOpen ? ' is-open' : ''}`}>
        {filters.map(filter => (
          <label key={filter.key} className="dd-field">
            <span>{filter.label}</span>
            {Array.isArray(filter.options) ? (
              <select
                name={filter.key}
                value={query[filter.key] ?? ''}
                onChange={event => update(filter.key, event.target.value)}
              >
                <option value="">Tất cả</option>
                {filter.options.map(option => (
                  <option key={String(option.value)} value={String(option.value)}>{option.label}</option>
                ))}
              </select>
            ) : (
              <input
                type={filter.type || 'text'}
                name={filter.key}
                value={query[filter.key] ?? ''}
                min={filter.min}
                placeholder={filter.placeholder || ''}
                onChange={event => update(filter.key, event.target.value)}
              />
            )}
          </label>
        ))}

        {sorts.length > 0 && (
          <label className="dd-field">
            <span>Sắp xếp</span>
            <select
              name="sort"
              value={sortValue}
              onChange={event => changeSort(event.target.value)}
            >
              {sorts.map(sort => (
                <option key={sort.value} value={sort.value}>{sort.label}</option>
              ))}
            </select>
          </label>
        )}

        <button type="button" className="dd-btn dd-btn-ghost" onClick={reset}>
          Đặt lại
        </button>
      </div>
    </form>
  );
}

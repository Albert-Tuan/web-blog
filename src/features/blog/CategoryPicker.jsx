import { useEffect, useState } from 'react';
import { categoriesApi } from '../../api/posts';
import { apiError } from '../../api/client';

/**
 * Bộ chọn danh mục có ô tìm và tải trang kế tiếp (B3), tránh chỉ tải 10 dòng đầu.
 */
export default function CategoryPicker({ value, initialLabel, onChange, disabled = false, error }) {
  const [search, setSearch] = useState('');
  const [page, setPage] = useState(1);
  const [items, setItems] = useState([]);
  const [totalPages, setTotalPages] = useState(1);
  const [loading, setLoading] = useState(false);
  const [loadError, setLoadError] = useState('');

  useEffect(() => {
    const controller = new AbortController();
    const timer = setTimeout(() => {
      setLoading(true);
      setLoadError('');
      categoriesApi.list({ page, pageSize: 10, search: search.trim() || undefined, sortBy: 'name', sortOrder: 'asc' }, controller.signal)
        .then(result => {
          if (controller.signal.aborted) return;
          setItems(prev => (page === 1 ? result.items : [...prev, ...result.items.filter(item => !prev.some(p => p.id === item.id))]));
          setTotalPages(result.totalPages || 1);
          setLoading(false);
        })
        .catch(err => {
          if (!controller.signal.aborted) {
            setLoadError(apiError(err));
            setLoading(false);
          }
        });
    }, 200);

    return () => {
      clearTimeout(timer);
      controller.abort();
    };
  }, [search, page]);

  const hasSelected = items.some(c => String(c.id) === String(value));

  return (
    <div className="dd-picker-box">
      <div className="dd-picker-row">
        <input
          type="search"
          aria-label="Tìm danh mục"
          placeholder="Tìm danh mục…"
          value={search}
          disabled={disabled}
          onChange={event => {
            setSearch(event.target.value);
            setPage(1);
          }}
        />
        {page < totalPages && (
          <button
            type="button"
            className="dd-btn dd-btn-ghost"
            disabled={disabled || loading}
            onClick={() => setPage(p => p + 1)}
          >
            {loading ? 'Đang tải…' : `Tải thêm (${page}/${totalPages})`}
          </button>
        )}
      </div>

      <select
        id="categoryId"
        name="categoryId"
        value={String(value ?? 1)}
        disabled={disabled}
        onChange={event => onChange(Number(event.target.value))}
      >
        {!hasSelected && (
          <option value={String(value ?? 1)}>{initialLabel || `Danh mục #${value ?? 1}`}</option>
        )}
        {items.map(cat => (
          <option key={cat.id} value={String(cat.id)}>
            {cat.name}
          </option>
        ))}
      </select>

      {loadError && <p role="alert" className="dd-field-error">{loadError}</p>}
      {error && <p role="alert" className="dd-field-error">{error}</p>}
    </div>
  );
}

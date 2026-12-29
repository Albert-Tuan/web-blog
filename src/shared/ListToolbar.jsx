// Thanh công cụ danh sách dùng chung: ô tìm, các bộ lọc và sắp xếp.
// query: object giá trị hiện tại trên URL · onChange(patch): object các trường đổi.
// filters: [{ key, label, options?: [{ value, label }], type?: 'date'|'number'|'text', placeholder? }]
// sorts: [{ value, label }].
// Chủ trang giữ query trên URL và tự gọi API; component này chỉ phát thay đổi.
export default function ListToolbar({ query = {}, onChange, filters = [], sorts = [] }) {
  const update = (key, value) => onChange?.({ [key]: value });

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
          value={query.search ?? ''}
          maxLength={100}
          placeholder="Nhập từ khóa…"
          onChange={event => update('search', event.target.value)}
        />
      </label>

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
                <option key={option.value} value={option.value}>{option.label}</option>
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
            value={query.sort ?? ''}
            onChange={event => {
              const [sortBy, sortOrder] = (event.target.value || '|').split('|');
              onChange?.({ sort: event.target.value, sortBy: sortBy || undefined, sortOrder: sortOrder || undefined });
            }}
          >
            {sorts.map(sort => (
              <option key={sort.value} value={sort.value}>{sort.label}</option>
            ))}
          </select>
        </label>
      )}

      <button type="button" className="dd-btn dd-btn-ghost" onClick={() => onChange?.({ reset: true })}>
        Đặt lại
      </button>
    </form>
  );
}

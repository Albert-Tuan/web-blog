import { AsyncState, ListToolbar, Pagination } from '../../shared';

// Khung chung của trang danh sách: tìm, lọc, khoảng ngày, bảng và phân trang.
// list là kết quả của useListPage; columns là tên cột; renderRow vẽ một dòng.
export default function ListPage({ list, filters, sorts, columns, renderRow }) {
  const { query, setQuery, data, error, retry } = list;
  return (
    <>
      <ListToolbar query={query} onChange={setQuery} filters={filters} sorts={sorts} />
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

      <AsyncState loading={!data && !error} error={error} empty={data?.totalItems === 0} onRetry={retry}>
        <div className="dd-table-wrap">
          <table className="dd-table">
            <thead><tr>{columns.map(column => <th key={column}>{column}</th>)}</tr></thead>
            <tbody>{data?.items.map(renderRow)}</tbody>
          </table>
        </div>
        <Pagination page={Number(query.page) || 1} pageSize={data?.pageSize} totalItems={data?.totalItems}
          totalPages={data?.totalPages} onPage={page => setQuery({ page: String(page) })} />
      </AsyncState>
    </>
  );
}

// Phân trang dùng chung. onPage(n) nhận số trang hợp lệ (1..totalPages).
// totalPages = ceil(totalItems / pageSize) theo hợp đồng backend.
export default function Pagination({ page = 1, pageSize = 10, totalItems = 0, totalPages = 0, onPage }) {
  if (!totalPages || totalPages <= 1) {
    return (
      <p className="dd-pagination-summary" role="status">
        {totalItems} mục · {pageSize} mục/trang
      </p>
    );
  }

  const go = next => {
    if (next >= 1 && next <= totalPages && next !== page) onPage?.(next);
  };

  return (
    <nav className="dd-pagination" aria-label="Phân trang">
      <button type="button" className="dd-btn dd-btn-ghost" disabled={page <= 1} onClick={() => go(page - 1)}>
        ← Trước
      </button>
      <span role="status" aria-live="polite">
        Trang {page} / {totalPages} · {totalItems} mục
      </span>
      <button type="button" className="dd-btn dd-btn-ghost" disabled={page >= totalPages} onClick={() => go(page + 1)}>
        Sau →
      </button>
    </nav>
  );
}

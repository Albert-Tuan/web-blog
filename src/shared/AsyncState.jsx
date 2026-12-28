// Trạng thái danh sách dùng chung: loading → lỗi (có thử lại) → rỗng → nội dung.
// Không báo thành công trước khi API xác nhận: chỉ render children khi không còn loading/error/empty.
export default function AsyncState({ loading, error, empty, onRetry, children }) {
  if (loading) return <p role="status" className="dd-state">Đang tải dữ liệu…</p>;
  if (error) return (
    <div role="alert" className="dd-state dd-state-error">
      <p>{error}</p>
      {onRetry && <button type="button" className="dd-btn dd-btn-ghost" onClick={onRetry}>Thử lại</button>}
    </div>
  );
  if (empty) return <p role="status" className="dd-state">Chưa có dữ liệu.</p>;
  return children;
}

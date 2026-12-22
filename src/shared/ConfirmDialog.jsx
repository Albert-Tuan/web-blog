import { useEffect, useRef } from 'react';

// Hộp thoại xác nhận dùng chung. Ghi rõ đối tượng và hậu quả qua title/message.
// busy: vô hiệu hóa nút khi đang gửi; giữ hộp thoại mở khi lỗi để dữ liệu nhập không mất.
// Esc = hủy, focus vào nút xác nhận khi mở, khóa cuộn nền.
export default function ConfirmDialog({ open, title, message, onConfirm, onCancel, busy = false }) {
  const confirmRef = useRef(null);

  useEffect(() => {
    if (!open) return;
    const previous = document.activeElement;
    confirmRef.current?.focus();
    const onKey = event => { if (event.key === 'Escape' && !busy) onCancel?.(); };
    document.addEventListener('keydown', onKey);
    return () => {
      document.removeEventListener('keydown', onKey);
      if (previous instanceof HTMLElement) previous.focus();
    };
  }, [open, busy, onCancel]);

  if (!open) return null;

  return (
    <div className="dd-dialog-backdrop" role="presentation" onClick={event => { if (event.target === event.currentTarget && !busy) onCancel?.(); }}>
      <div role="dialog" aria-modal="true" aria-labelledby="dd-confirm-title" aria-describedby="dd-confirm-message" className="dd-dialog">
        <h2 id="dd-confirm-title">{title}</h2>
        <p id="dd-confirm-message">{message}</p>
        <div className="dd-dialog-actions">
          <button type="button" className="dd-btn dd-btn-ghost" disabled={busy} onClick={onCancel}>Hủy</button>
          <button type="button" ref={confirmRef} className="dd-btn dd-btn-danger" disabled={busy} onClick={onConfirm}>
            {busy ? 'Đang xử lý…' : 'Xác nhận'}
          </button>
        </div>
      </div>
    </div>
  );
}

import Dialog from './Dialog';

// Hộp thoại xác nhận dùng chung. Ghi rõ đối tượng và hậu quả qua title/message.
// busy: vô hiệu hóa nút khi đang gửi; giữ hộp thoại mở khi lỗi để dữ liệu nhập không mất.
export default function ConfirmDialog({ open, title, message, onConfirm, onCancel, busy = false, children }) {
  return (
    <Dialog
      open={open}
      title={title}
      description={message}
      onClose={() => { if (!busy) onCancel?.(); }}
      busy={busy}
      initialFocus="last"
      footer={<div className="dd-dialog-actions">
        <button type="button" className="dd-btn dd-btn-ghost" disabled={busy} onClick={onCancel}>Hủy</button>
        <button type="button" className="dd-btn dd-btn-danger" disabled={busy} onClick={onConfirm}>
          {busy ? 'Đang xử lý…' : 'Xác nhận'}
        </button>
      </div>}
    >
      {children}
    </Dialog>
  );
}

import { useEffect, useRef } from 'react';

// Hộp thoại chi tiết: Esc hoặc nút Đóng để thoát. children là nội dung, actions là các nút thêm.
export default function Dialog({ title, busy = false, onClose, actions, children }) {
  const closeRef = useRef(null);

  // Mở thì đưa con trỏ vào nút Đóng, đóng thì trả về chỗ cũ.
  useEffect(() => {
    const previous = document.activeElement;
    closeRef.current?.focus();
    return () => previous?.focus?.();
  }, []);

  useEffect(() => {
    const handleKeyDown = event => { if (event.key === 'Escape' && !busy) onClose(); };
    document.addEventListener('keydown', handleKeyDown);
    return () => document.removeEventListener('keydown', handleKeyDown);
  }, [onClose, busy]);

  return (
    <div className="dd-dialog-backdrop" role="presentation">
      <div className="dd-dialog" role="dialog" aria-modal="true" aria-labelledby="services-dialog-title">
        <h2 id="services-dialog-title">{title}</h2>
        {children}
        <div className="dd-dialog-actions">
          <button type="button" ref={closeRef} className="dd-btn dd-btn-ghost" disabled={busy} onClick={onClose}>Đóng</button>
          {actions}
        </div>
      </div>
    </div>
  );
}

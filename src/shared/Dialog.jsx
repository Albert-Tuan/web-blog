import { useEffect, useId, useRef } from 'react';

// Hộp thoại dùng chung cho Edit/Detail/Confirm của quản trị:
// initial focus, Escape, giữ focus trong dialog, trả focus về nút mở,
// giới hạn chiều cao theo viewport để mọi nút luôn tiếp cận được.
export default function Dialog({
  open, title, description, onClose, busy = false,
  initialFocus = 'first', footer, children,
}) {
  const backdropRef = useRef(null);
  const dialogRef = useRef(null);
  const titleId = useId();
  const descriptionId = useId();

  useEffect(() => {
    if (!open) return undefined;
    const previous = document.activeElement instanceof HTMLElement ? document.activeElement : null;
    const focusables = () => Array.from(
      dialogRef.current?.querySelectorAll('button:not(:disabled), input:not(:disabled), select:not(:disabled), textarea:not(:disabled), a[href]') ?? [],
    );
    const target = initialFocus === 'dialog' ? dialogRef.current
      : (focusables()[initialFocus === 'last' ? focusables().length - 1 : 0] ?? dialogRef.current);
    target?.focus();

    const onKey = event => {
      if (event.key === 'Escape' && !busy) {
        event.stopPropagation();
        onClose?.();
        return;
      }
      if (event.key !== 'Tab') return;
      const items = focusables();
      if (items.length === 0) {
        event.preventDefault();
        dialogRef.current?.focus();
        return;
      }
      const first = items[0];
      const last = items[items.length - 1];
      const active = document.activeElement;
      if (!dialogRef.current?.contains(active)) {
        event.preventDefault();
        (event.shiftKey ? last : first).focus();
      } else if (active === first && event.shiftKey) {
        event.preventDefault();
        last.focus();
      } else if (active === last && !event.shiftKey) {
        event.preventDefault();
        first.focus();
      }
    };
    document.addEventListener('keydown', onKey, true);
    return () => {
      document.removeEventListener('keydown', onKey, true);
      previous?.focus();
    };
  }, [open, busy, onClose, initialFocus]);

  if (!open) return null;

  return (
    <div
      ref={backdropRef}
      className="dd-dialog-backdrop"
      role="presentation"
      onClick={event => { if (event.target === event.currentTarget && !busy) onClose?.(); }}
    >
      <div
        ref={dialogRef}
        tabIndex={-1}
        className="dd-dialog"
        role="dialog"
        aria-modal="true"
        aria-labelledby={titleId}
        aria-describedby={description ? descriptionId : undefined}
      >
        <h2 id={titleId}>{title}</h2>
        {description && <p id={descriptionId} className="dd-dialog-description">{description}</p>}
        <div className="dd-dialog-body">{children}</div>
        {footer}
      </div>
    </div>
  );
}

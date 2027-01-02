import { useEffect, useId, useRef, useState } from 'react';
import { Link } from 'react-router-dom';

// Bấm vào tên để mở các trang cá nhân. Đóng khi chọn mục, bấm ra ngoài hoặc nhấn Escape.
export default function UserMenu({ name, links, isActive, isAdmin, onLogout }) {
  const [open, setOpen] = useState(false);
  const menuId = useId();
  const boxRef = useRef(null);
  const buttonRef = useRef(null);
  const close = () => setOpen(false);

  useEffect(() => {
    if (!open) return undefined;
    const onPointerDown = event => { if (!boxRef.current?.contains(event.target)) setOpen(false); };
    const onKeyDown = event => {
      if (event.key !== 'Escape') return;
      setOpen(false);
      buttonRef.current?.focus();
    };
    document.addEventListener('pointerdown', onPointerDown);
    document.addEventListener('keydown', onKeyDown);
    return () => {
      document.removeEventListener('pointerdown', onPointerDown);
      document.removeEventListener('keydown', onKeyDown);
    };
  }, [open]);

  return (
    <div className="user-menu header-desktop-only" ref={boxRef}>
      <button type="button" className="user-menu-button" ref={buttonRef} aria-expanded={open} aria-controls={menuId}
        onClick={() => setOpen(value => !value)}>
        <span className="user-avatar" aria-hidden="true">{name.trim().charAt(0).toUpperCase()}</span>
        <span className="user-menu-name">{name}</span>
        <span aria-hidden="true">▾</span>
      </button>
      {open && (
        <ul id={menuId} className="user-menu-list">
          {links.map(route => (
            <li key={route.path}>
              <Link to={route.path} onClick={close} aria-current={isActive(route.path) ? 'page' : undefined}>{route.label}</Link>
            </li>
          ))}
          {isAdmin && <li className="user-menu-split"><Link to="/admin" onClick={close}>Trang quản trị</Link></li>}
          <li className="user-menu-split">
            <button type="button" onClick={() => { close(); onLogout(); }}>Đăng xuất</button>
          </li>
        </ul>
      )}
    </div>
  );
}

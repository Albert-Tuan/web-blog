import { useCallback, useEffect, useId, useRef, useState } from 'react';
import { createPortal } from 'react-dom';
import { adminApi } from '../api/admin';
import { apiError } from '../api/client';
import { AsyncState, ConfirmDialog, Dialog, ListToolbar, Pagination } from '../shared';
import { parseBoolean, sortParams, useListQuery } from '../shared/listQuery';

const CURRENT_YEAR = new Date().getFullYear();
const USER_SORTS = [
  { value: 'createdAt|desc', label: 'Mới tạo trước' },
  { value: 'createdAt|asc', label: 'Cũ trước' },
  { value: 'displayName|asc', label: 'Tên A–Z' },
  { value: 'displayName|desc', label: 'Tên Z–A' },
  { value: 'email|asc', label: 'Email A–Z' },
  { value: 'email|desc', label: 'Email Z–A' },
];

const STATUS_FILTER = { key: 'isActive', label: 'Trạng thái', options: [{ value: 'true', label: 'Đang hoạt động' }, { value: 'false', label: 'Đã khóa' }] };

const USER_FILTERS = [
  { key: 'role', label: 'Vai trò', options: [{ value: 'User', label: 'User' }, { value: 'Admin', label: 'Admin' }] },
  STATUS_FILTER,
  { key: 'emailConfirmed', label: 'Xác minh email', options: [{ value: 'true', label: 'Đã xác nhận' }, { value: 'false', label: 'Chưa xác nhận' }] },
];

const ADMIN_ALLOWED = ['search', 'isActive', 'sort', 'sortBy', 'sortOrder', 'page', 'pageSize'];
const USER_ALLOWED = ['search', 'role', 'isActive', 'emailConfirmed', 'sort', 'sortBy', 'sortOrder', 'page', 'pageSize'];

const ADMIN_FILTERS = [STATUS_FILTER];

const EDIT_FIELDS = [
  { name: 'displayName', label: 'Tên hiển thị', required: true, minLength: 2, maxLength: 80 },
  { name: 'birthYear', label: 'Năm sinh', type: 'number', min: 1900, max: CURRENT_YEAR },
  { name: 'address', label: 'Địa chỉ', maxLength: 255 },
  { name: 'phoneNumber', label: 'Số điện thoại', maxLength: 20 },
];
const CREATE_FIELDS = [
  { name: 'displayName', label: 'Tên hiển thị', required: true, minLength: 2, maxLength: 80 },
  { name: 'email', label: 'Email', type: 'email', required: true, maxLength: 254 },
  { name: 'password', label: 'Mật khẩu', type: 'password', required: true, minLength: 12, maxLength: 128 },
];
const ACTIVE_FIELDS = [
  { name: 'isActive', label: 'Trạng thái mới', type: 'select', options: [
    { value: true, label: 'Hoạt động' }, { value: false, label: 'Đã khóa' }
  ] },
];
const ROLE_FIELDS = [
  { name: 'role', label: 'Vai trò mới', type: 'select', options: [
    { value: 'User', label: 'User' }, { value: 'Admin', label: 'Admin' }
  ] },
];
const PASSWORD_FIELDS = [
  { name: 'newPassword', label: 'Mật khẩu mới', type: 'password', required: true, minLength: 12, maxLength: 128 },
];

// Chấp nhận cả dạng URL mới (sort=field|order) lẫn dạng rời (sortBy=&sortOrder=) để
// mọi liên kết/refresh đều gửi đúng tham số sort cho backend.
function apiParams(query) {
  const result = { page: query.page || '1', pageSize: query.pageSize || '10' };
  if (query.search) result.search = query.search.trim();
  if (query.sort) sortParams(query.sort, result);
  else if (query.sortBy && query.sortOrder) { result.sortBy = query.sortBy; result.sortOrder = query.sortOrder; }
  for (const key of ['role', 'isActive', 'emailConfirmed', 'code']) {
    if (query[key]) result[key] = query[key];
  }
  return result;
}

function staleOrAuthError(error, goLogin) {
  const status = error.response?.status;
  const code = error.response?.data?.code;
  if (status === 401 && goLogin) goLogin();
  if (status === 409 && code === 'stale_version') {
    return `${apiError(error)} (stale_version). Vui lòng xem lại dữ liệu mới nhất trước khi thao tác tiếp theo.`;
  }
  return apiError(error);
}

function useAdminRequest() {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const run = useCallback(async action => {
    if (busy) return null;
    setBusy(true); setError('');
    try { return await action(); }
    catch (err) { setError(staleOrAuthError(err, null)); return null; }
    finally { setBusy(false); }
  }, [busy]);
  return { busy, error, setError, run };
}

// UI-R2: mỗi dòng/card chỉ có tối đa 3 thao tác trực tiếp (Chi tiết, Khóa/Mở khóa,
// Thao tác). Các thao tác còn lại nằm duy nhất trong menu Thao tác để không trùng lặp.
// Chỉ một menu được mở tại một thời điểm (trang cha giữ openMenuId).
// Tính vị trí ban đầu từ trigger để Portal render đúng ngay lần đầu (không nháy off-screen).
function computeMenuPosition(trigger, height = 200) {
  const rect = trigger.getBoundingClientRect();
  const margin = 8;
  const gap = 4;
  const width = 180;
  let top = rect.bottom + gap;
  if (top + height > window.innerHeight - margin && rect.top - gap - height >= margin) {
    top = rect.top - gap - height;
  }
  top = Math.max(margin, Math.min(top, window.innerHeight - height - margin));
  const left = Math.max(margin, Math.min(rect.right - width, window.innerWidth - width - margin));
  return { top, left };
}

// UI-R2: mỗi dòng/card chỉ có tối đa 3 thao tác trực tiếp (Chi tiết, Khóa/Mở khóa,
// Thao tác). Các thao tác còn lại nằm duy nhất trong menu Thao tác để không trùng lặp.
// Menu được render qua Portal trên document.body để không bao giờ bị vùng cuộn
// .dd-table-wrap (overflow-x:auto) hay stacking context của bảng cắt.
function RowActions({ item, onDetail, onEdit, onLock, onRole, onDelete, onResetPassword, busy, menuOpen, onToggleMenu, onCloseMenu }) {
  const menuRef = useRef(null);
  const triggerRef = useRef(null);
  const menuId = useId();
  const [position, setPosition] = useState(null);
  const handleToggle = () => {
    if (!menuOpen && triggerRef.current) setPosition(computeMenuPosition(triggerRef.current));
    onToggleMenu(!menuOpen);
  };
  useEffect(() => {
    if (!menuOpen) return undefined;
    const update = () => {
      const trigger = triggerRef.current;
      const menu = menuRef.current;
      if (!trigger || !menu) return;
      const next = computeMenuPosition(trigger, menu.offsetHeight || 200);
      const top = `${Math.round(next.top)}px`;
      const left = `${Math.round(next.left)}px`;
      if (menu.style.top !== top || menu.style.left !== left) {
        menu.style.top = top;
        menu.style.left = left;
      }
    };
    const raf = requestAnimationFrame(update);
    window.addEventListener('scroll', update, true);
    window.addEventListener('resize', update);
    return () => {
      cancelAnimationFrame(raf);
      window.removeEventListener('scroll', update, true);
      window.removeEventListener('resize', update);
    };
  }, [menuOpen]);
  useEffect(() => {
    if (!menuOpen) return undefined;
    const trigger = triggerRef.current;
    const outside = event => {
      if (menuRef.current?.contains(event.target) || trigger?.contains(event.target)) return;
      onCloseMenu();
      if (trigger && menuRef.current?.contains(document.activeElement)) trigger.focus();
    };
    const escape = event => {
      if (event.key === 'Escape') {
        onCloseMenu();
        trigger?.focus();
      }
    };
    document.addEventListener('pointerdown', outside);
    document.addEventListener('keydown', escape);
    return () => {
      document.removeEventListener('pointerdown', outside);
      document.removeEventListener('keydown', escape);
    };
  }, [menuOpen, onCloseMenu]);

  const act = callback => () => { onCloseMenu(); callback(item); };

  return (
    <div className="post-actions dd-row-actions">
      <button type="button" className="dd-btn dd-btn-ghost" disabled={busy} onClick={() => onDetail(item)}>Chi tiết</button>
      <button type="button" className="dd-btn dd-btn-ghost" disabled={busy} onClick={() => onLock(item)}>
        {item.isActive ? 'Khóa' : 'Mở khóa'}
      </button>
      <span className="dd-action-menu" ref={menuRef}>
        <button type="button" ref={triggerRef} className="dd-btn dd-btn-ghost" disabled={busy}
          aria-haspopup="menu" aria-expanded={menuOpen} aria-controls={menuId}
          onClick={handleToggle}>Thao tác</button>
      </span>
      {menuOpen && createPortal(
        <div id={menuId} ref={menuRef} role="menu" className="dd-action-menu-list"
          style={position
            ? { position: 'fixed', top: `${Math.round(position.top)}px`, left: `${Math.round(position.left)}px`, right: 'auto' }
            : { position: 'fixed', top: '8px', left: '8px', right: 'auto' }}>
          <button type="button" role="menuitem" className="dd-btn dd-btn-ghost" onClick={act(onEdit)}>Chỉnh sửa</button>
          <button type="button" role="menuitem" className="dd-btn dd-btn-ghost" onClick={act(onRole)}>Đổi vai trò</button>
          {onResetPassword && item.role === 'Admin' && (
            <button type="button" role="menuitem" className="dd-btn dd-btn-ghost" onClick={act(onResetPassword)}>Đặt lại mật khẩu</button>
          )}
          <button type="button" role="menuitem" className="dd-btn dd-btn-danger" onClick={act(onDelete)}>Xóa mềm</button>
        </div>,
        document.body
      )}
    </div>
  );
}

// Một <tr> duy nhất cho cả desktop table và mobile card (CSS biến đổi bố cục):
// không render trùng hai bộ thao tác có thể nhận focus.
function ActionRow({ item, busy, menuOpen, onToggleMenu, onCloseMenu, ...handlers }) {
  const created = item.createdAt ? new Date(item.createdAt).toLocaleDateString('vi-VN') : '—';
  return (
    <tr className="dd-user-row">
      <td data-label="Tên hiển thị" className="dd-cell-name">{item.displayName}</td>
      <td data-label="Email" className="dd-cell-email">{item.email}</td>
      <td data-label="Vai trò"><span className="dd-badge">{item.role ?? '—'}</span></td>
      <td data-label="Trạng thái"><span className={`dd-status ${item.isActive ? 'is-active' : 'is-locked'}`}>{item.isActive ? 'Hoạt động' : 'Đã khóa'}</span></td>
      <td data-label="Xác minh">{item.emailConfirmed ? 'Đã xác nhận' : 'Chưa xác nhận'}</td>
      <td data-label="Ngày tạo" className="dd-cell-created">{created}</td>
      <td data-label="Thao tác" className="dd-cell-actions">
        <RowActions item={item} busy={busy} menuOpen={menuOpen} onToggleMenu={onToggleMenu} onCloseMenu={onCloseMenu} {...handlers} />
      </td>
    </tr>
  );
}

function DetailView({ item }) {
  const rows = [
    ['Tên', item.displayName],
    ['Email', item.email],
    ['Trạng thái', item.isActive ? 'Hoạt động' : 'Đã khóa'],
    ['Vai trò', item.role ?? '—'],
    ['Xác minh', item.emailConfirmed ? 'Đã xác nhận' : 'Chưa xác nhận'],
    ['Ngày tạo', item.createdAt ? new Date(item.createdAt).toLocaleString('vi-VN') : '—'],
    ['Năm sinh', item.birthYear ?? 'Chưa cập nhật'],
    ['Điện thoại', item.phoneNumber || 'Chưa cập nhật'],
    ['Địa chỉ', item.address || 'Chưa cập nhật'],
  ];
  return (
    <dl className="dd-detail-list">
      {rows.map(([label, value]) => (
        <div key={label} className="dd-detail-row"><dt>{label}</dt><dd>{value}</dd></div>
      ))}
    </dl>
  );
}

function EditDialog({ open, title, description, fields, value, onChange, onSubmit, onCancel, busy, error, readOnly = false, children }) {
  return (
    <Dialog open={open} title={title} description={description} onClose={onCancel}
      busy={busy} readOnly={readOnly} initialFocus={readOnly ? 'dialog' : 'first'}
      footer={<div className="dd-dialog-actions">
        <button type="button" className="dd-btn dd-btn-ghost" disabled={busy} onClick={onCancel}>
          {readOnly ? 'Đóng' : 'Hủy'}
        </button>
        {!readOnly && <button type="submit" form="dd-edit-form" className="dd-btn" disabled={busy}>{busy ? 'Đang xử lý…' : 'Lưu thay đổi'}</button>}
      </div>}
    >
      <form id="dd-edit-form" onSubmit={event => { event.preventDefault(); if (!busy) onSubmit(); }}>
        {fields.map(field => (
          <label key={field.name} className="dd-field">
            <span>{field.label}</span>
            {field.type === 'select' ? (
              <select name={field.name} value={value[field.name] ?? ''} disabled={busy}
                onChange={event => onChange({ ...value, [field.name]: event.target.value })}>
                {field.options.map(option => (
                  <option key={String(option.value)} value={String(option.value)}>{option.label}</option>
                ))}
              </select>
            ) : (
              <input name={field.name} type={field.type || 'text'} value={value[field.name] ?? ''}
                min={field.min} max={field.max} minLength={field.minLength} maxLength={field.maxLength}
                required={field.required} disabled={busy}
                onChange={event => onChange({ ...value, [field.name]: event.target.value })} />
            )}
          </label>
        ))}
        {children}
        {error && <p role="alert" className="api-error">{error}</p>}
      </form>
    </Dialog>
  );
}

// Trang dùng chung cho /admin/users (toàn hệ thống) và /admin/admins (cố định role Admin).
export default function AdminUsersPage({ onlyAdmin = false }) {
  // requestState phân biệt rõ loading / error / empty / success kể cả khi 503 ở lần đầu.
  const [items, setItems] = useState(null);
  const [totalItems, setTotalItems] = useState(0);
  const [requestState, setRequestState] = useState({ key: '', status: 'idle' });
  const [listError, setListError] = useState('');
  const [dialog, setDialog] = useState(null);
  const [form, setForm] = useState({});
  const [confirm, setConfirm] = useState(null);
  const [confirmForm, setConfirmForm] = useState({});
  const [notice, setNotice] = useState('');
  const [detailError, setDetailError] = useState('');
  const [detailRetry, setDetailRetry] = useState(null);
  const [requestEpoch, setRequestEpoch] = useState(0);
  const { busy, error: actionError, setError, run } = useAdminRequest();
  const [openMenuId, setOpenMenuId] = useState(null);
  const closeMenu = useCallback(() => setOpenMenuId(null), []);

  const clearNotice = useCallback(() => setNotice(''), []);
  const [query, setQuery] = useListQuery(onlyAdmin ? ADMIN_ALLOWED : USER_ALLOWED, clearNotice);
  // CODE-01: ListToolbar là nơi duy nhất debounce search 300ms; trang chỉ dùng
  // query.search từ URL nên không còn debounce thứ hai làm trễ request.
  const baseParams = apiParams(query);
  const requestKey = JSON.stringify(baseParams);

  // Loading/error/empty/success tách bạch: 503 lần đầu phải hiện lỗi + Thử lại,
  // không bị kẹt ở "Đang tải dữ liệu…" do !data.
  useEffect(() => {
    const controller = new AbortController();
    (onlyAdmin ? adminApi.admins : adminApi.users)(JSON.parse(requestKey), { signal: controller.signal })
      .then(result => {
        if (controller.signal.aborted) return;
        setItems(result.items);
        setTotalItems(result.totalItems);
        setListError('');
        setRequestState({ key: requestKey, status: 'success' });
        if (result.totalPages > 0 && result.page > result.totalPages) setQuery({ page: String(result.totalPages) });
      })
      .catch(err => { if (!controller.signal.aborted) { setListError(staleOrAuthError(err, null)); setRequestState({ key: requestKey, status: 'error' }); } });
    return () => controller.abort();
  }, [onlyAdmin, requestKey, requestEpoch, setQuery]);

  const refresh = () => { setListError(''); setRequestState({ key: requestKey, status: 'pending' }); setRequestEpoch(epoch => epoch + 1); };

  // FE-01: dùng Version của dữ liệu đã xác nhận trên dòng/chi tiết, không gọi
  // latestItem ngay trước DELETE (gây optimistic concurrency giả tạo) và không retry.
  const submitConfirm = async () => {
    const { target, kind } = confirm;
    const ok = await run(async () => {
      if (kind === 'delete') await adminApi.deleteUser(target.id, target.version);
      else if (kind === 'active') await adminApi.setActive(target.id, { isActive: !target.isActive, version: target.version });
      else if (kind === 'role') await adminApi.setRole(target.id, { role: confirmForm.role, version: target.version });
    });
    if (ok !== null) { setConfirm(null); setNotice('Thao tác đã được thực hiện.'); refresh(); }
  };

  const submitDialog = async () => {
    const target = dialog?.target;
    const ok = await run(async () => {
      if (dialog.kind === 'edit') {
        await adminApi.updateUser(target.id, {
          displayName: form.displayName, birthYear: form.birthYear === '' || form.birthYear === undefined ? null : Number(form.birthYear),
          address: form.address || null, phoneNumber: form.phoneNumber || null,
          version: Number(target.version),
        });
      } else if (dialog.kind === 'create') {
        await adminApi.createAdmin({ displayName: form.displayName.trim(), email: form.email.trim(), password: form.password });
      } else if (dialog.kind === 'active') {
        // FE-06: select trả chuỗi, chuyển sang boolean thật trước khi serialize JSON.
        await adminApi.setActive(target.id, { isActive: parseBoolean(form.isActive), version: Number(target.version) });
      } else if (dialog.kind === 'role') {
        await adminApi.setRole(target.id, { role: form.role, version: Number(target.version) });
      } else if (dialog.kind === 'password') {
        const response = await adminApi.resetAdminPassword(target.id, { newPassword: form.newPassword, version: Number(target.version) });
        const warning = response?.data?.warning;
        if (warning === 'password_changed_mail_unavailable') {
          setDialog(null); refresh();
          setNotice('Đã đổi mật khẩu và thu hồi phiên, nhưng không gửi được email thông báo. Vui lòng báo cho người dùng qua kênh khác.');
          return false;
        }
      }
      return true;
    });
    if (ok === true) { setDialog(null); setNotice('Thao tác đã được thực hiện.'); refresh(); }
  };

  const openFor = async (kind, item) => {
    setError('');
    setDetailError('');
    if (kind === 'create') {
      setForm({ displayName: '', email: '', password: '' });
      setDialog({ kind, target: null });
      return;
    }
    const fetchDetail = () => adminApi.user(item.id).then(current => {
      setDetailError('');
      setDialog({ kind, target: { ...current } });
      if (kind === 'edit') setForm({
        displayName: current.displayName ?? '', birthYear: current.birthYear ?? '',
        address: current.address ?? '', phoneNumber: current.phoneNumber ?? '',
      });
      else if (kind === 'active') setForm({ isActive: !current.isActive });
      else if (kind === 'role') setForm({ role: current.role === 'Admin' ? 'User' : 'Admin' });
      else if (kind === 'password') setForm({ newPassword: '' });
    }).catch(err => {
      // FE-09: báo lỗi ở trang, không lưu error vào dialog chưa render; cho phép Thử lại.
      setDetailError(staleOrAuthError(err, null));
      setDetailRetry(() => () => openFor(kind, item));
    });
    await fetchDetail();
  };

  // FE-07/FE-09: chọn hành động theo dialog kind một lần duy nhất.
  const dialogFields = dialog?.kind === 'edit' ? EDIT_FIELDS
    : dialog?.kind === 'create' ? CREATE_FIELDS
    : dialog?.kind === 'active' ? ACTIVE_FIELDS
    : dialog?.kind === 'role' ? ROLE_FIELDS
    : dialog?.kind === 'password' ? PASSWORD_FIELDS : [];

  const dialogTitle = dialog?.kind === 'detail' ? `Chi tiết ${dialog?.target?.displayName}`
    : dialog?.kind === 'edit' ? `Chỉnh sửa ${dialog?.target?.displayName}`
    : dialog?.kind === 'create' ? 'Thêm Admin mới'
    : dialog?.kind === 'active' ? `${dialog?.target?.isActive ? 'Khóa' : 'Mở khóa'} ${dialog?.target?.displayName}`
    : dialog?.kind === 'role' ? `Đổi vai trò ${dialog?.target?.displayName}`
    : dialog?.kind === 'password' ? `Đặt lại mật khẩu ${dialog?.target?.displayName ?? ''}` : '';

  const dialogDescription = dialog?.kind === 'active'
    ? (dialog?.target?.isActive
      ? 'Khóa tài khoản sẽ thu hồi mọi phiên và token xác minh; mở khóa sau đó không khôi phục phiên cũ.'
      : 'Mở khóa cho phép đăng nhập lại; phiên cũ đã thu hồi không được phục hồi.')
    : dialog?.kind === 'role' ? 'Đổi vai trò sẽ thu hồi mọi phiên đăng nhập của tài khoản này ngay lập tức.' : undefined;

  return (
    <section className="dd-panel" aria-label={onlyAdmin ? 'Quản trị Admin' : 'Quản trị người dùng'}>
      <div className="dd-panel-head">
        <h1>{onlyAdmin ? 'Quản trị Admin' : 'Quản lý người dùng'}</h1>
        {onlyAdmin && <button type="button" className="dd-btn" disabled={busy} onClick={() => openFor('create')}>Thêm Admin</button>}
      </div>
      {notice && <p role="status" className="dd-state">{notice}</p>}
      {detailError && <div role="alert" className="dd-state dd-state-error">
        <p>{detailError}</p>
        {detailRetry && <button type="button" className="dd-btn dd-btn-ghost" onClick={() => detailRetry()}>Thử lại</button>}
      </div>}
      <ListToolbar query={query} onChange={setQuery}
        filters={onlyAdmin ? ADMIN_FILTERS : USER_FILTERS}
        sorts={USER_SORTS} />
      <AsyncState loading={!listError && (!items || (requestState.key === requestKey && requestState.status === 'pending'))}
        error={listError} empty={totalItems === 0} onRetry={refresh}>
        <div className="dd-table-wrap dd-users-table-wrap">
          <table className="dd-table dd-users-table">
            <thead><tr>
              <th>Tên hiển thị</th><th>Email</th><th>Vai trò</th><th>Trạng thái</th>
              <th>Xác minh</th><th>Ngày tạo</th><th>Thao tác</th>
            </tr></thead>
            <tbody>
              {items?.map(item => (
                <ActionRow key={item.id} item={item} busy={busy}
                  menuOpen={openMenuId === item.id}
                  onToggleMenu={() => setOpenMenuId(current => current === item.id ? null : item.id)}
                  onCloseMenu={closeMenu}
                  onDetail={row => openFor('detail', row)} onEdit={row => openFor('edit', row)}
                  onLock={row => openFor('active', row)} onRole={row => openFor('role', row)}
                  onDelete={row => setConfirm({ kind: 'delete', target: row })}
                  onResetPassword={onlyAdmin ? row => openFor('password', row) : null} />
              ))}
            </tbody>
          </table>
        </div>
        <Pagination page={Number(baseParams.page)} pageSize={Number(baseParams.pageSize)} totalItems={totalItems}
          totalPages={Math.max(1, Math.ceil(totalItems / Number(baseParams.pageSize)))} onPage={page => setQuery({ page: String(page) })} />
      </AsyncState>

      <EditDialog key={dialog?.kind ?? 'none'} open={Boolean(dialog)}
        title={dialogTitle} description={dialogDescription}
        fields={dialogFields} value={form} onChange={setForm} onSubmit={submitDialog}
        onCancel={() => { setDialog(null); setError(''); }} busy={busy} error={actionError}
        readOnly={dialog?.kind === 'detail'}>
        {dialog?.kind === 'detail' && <DetailView item={dialog.target} />}
      </EditDialog>

      <ConfirmDialog open={Boolean(confirm)} busy={busy}
        title={confirm?.kind === 'delete' ? `Xóa mềm ${confirm?.target?.displayName}?`
          : confirm?.kind === 'active' ? `${confirm?.target?.isActive ? 'Khóa' : 'Mở khóa'} ${confirm?.target?.displayName}?`
          : `Đổi vai trò ${confirm?.target?.displayName}?`}
        message={confirm?.kind === 'delete'
          ? 'Tài khoản sẽ bị khóa, mọi phiên và token xác minh bị thu hồi, không đăng nhập lại được. Bài viết và lịch sử vẫn giữ nguyên.'
          : confirm?.kind === 'active'
            ? (confirm?.target?.isActive ? 'Tài khoản sẽ bị khóa, mọi phiên và token xác minh bị thu hồi. Mở khóa sau đó không khôi phục phiên cũ.'
              : 'Tài khoản sẽ mở khóa để đăng nhập lại; mọi phiên cũ không được phục hồi.')
            : 'Vai trò thay đổi sẽ thu hồi mọi phiên của tài khoản này ngay lập tức.'}
        onConfirm={submitConfirm}
        onCancel={() => { setConfirm(null); setError(''); }}>
        {confirm?.kind === 'role' && (
          <label className="dd-field">
            <span>Vai trò mới</span>
            <select value={confirmForm.role ?? ''} disabled={busy}
              onChange={event => setConfirmForm({ role: event.target.value })}>
              <option value="User">User</option><option value="Admin">Admin</option>
            </select>
          </label>
        )}
        {actionError && <p role="alert" className="api-error">{actionError}</p>}
      </ConfirmDialog>
    </section>
  );
}

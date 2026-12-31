import { useCallback, useEffect, useMemo, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { adminApi } from '../api/admin';
import { apiError } from '../api/client';
import { AsyncState, ListToolbar, Pagination } from '../shared';

const USER_SORTS = [
  { value: 'createdAt|desc', label: 'Mới tạo trước' },
  { value: 'createdAt|asc', label: 'Cũ trước' },
  { value: 'displayName|asc', label: 'Tên A–Z' },
  { value: 'displayName|desc', label: 'Tên Z–A' },
  { value: 'email|asc', label: 'Email A–Z' },
  { value: 'email|desc', label: 'Email Z–A' },
];

const USER_FILTERS = [
  { key: 'role', label: 'Vai trò', options: [{ value: 'User', label: 'User' }, { value: 'Admin', label: 'Admin' }] },
  { key: 'isActive', label: 'Trạng thái', options: [{ value: 'true', label: 'Đang hoạt động' }, { value: 'false', label: 'Đã khóa' }] },
  { key: 'emailConfirmed', label: 'Xác minh email', options: [{ value: 'true', label: 'Đã xác nhận' }, { value: 'false', label: 'Chưa xác nhận' }] },
];

const ADMIN_ALLOWED = ['search', 'isActive', 'sort', 'page', 'pageSize'];
const USER_ALLOWED = ['search', 'role', 'isActive', 'emailConfirmed', 'sort', 'page', 'pageSize'];

const ADMIN_FILTERS = [
  { key: 'isActive', label: 'Trạng thái', options: [{ value: 'true', label: 'Đang hoạt động' }, { value: 'false', label: 'Đã khóa' }] },
];

// Đồng bộ mọi tham số query (search/filter/page/sort) với URL để refresh giữ nguyên trạng thái.
function useQueryState(allowed) {
  const [params, setParams] = useSearchParams();
  const query = useMemo(() => {
    const out = {};
    for (const key of allowed) {
      const value = params.get(key);
      if (value !== null && value !== '') out[key] = value;
    }
    return out;
  }, [params, allowed]);
  const setQuery = useCallback(patch => {
    const next = new URLSearchParams(params);
    if (patch.reset) {
      for (const key of allowed) next.delete(key);
      setParams(next, { replace: true });
      return;
    }
    const changedKeys = Object.keys(patch).filter(key => key !== 'sort');
    for (const [key, value] of Object.entries(patch)) {
      if (key === 'sort') continue;
      if (value === '' || value === undefined || value === null) next.delete(key);
      else next.set(key, String(value));
    }
    // Đổi filter/search/sort/pageSize quay về trang 1.
    if (changedKeys.some(key => key !== 'page')) next.delete('page');
    setParams(next, { replace: true });
  }, [params, setParams, allowed]);
  return [query, setQuery];
}

function apiParams(query) {
  const result = { page: query.page || '1', pageSize: query.pageSize || '10' };
  if (query.search) result.search = query.search;
  if (query.sort) {
    const [sortBy, sortOrder] = query.sort.split('|');
    if (sortBy && sortOrder) { result.sortBy = sortBy; result.sortOrder = sortOrder; }
  }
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
    return `${apiError(error)} (stale_version). Vui lòng tải lại trước khi thao tác.`;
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

function ActionRow({ item, onDetail, onEdit, onLock, onRole, onDelete, onResetPassword, busy }) {
  return (
    <tr>
      <td>{item.displayName}</td>
      <td>{item.email}</td>
      <td><span className="dd-badge">{item.role ?? '—'}</span></td>
      <td>{item.isActive ? 'Hoạt động' : 'Đã khóa'}</td>
      <td>{item.emailConfirmed ? 'Đã xác nhận' : 'Chưa xác nhận'}</td>
      <td>{new Date(item.createdAt).toLocaleDateString('vi-VN')}</td>
      <td>
        <div className="post-actions">
          <button type="button" className="dd-btn dd-btn-ghost" disabled={busy} onClick={() => onDetail(item)}>Chi tiết</button>
          <button type="button" className="dd-btn dd-btn-ghost" disabled={busy} onClick={() => onEdit(item)}>Sửa</button>
          <button type="button" className="dd-btn dd-btn-ghost" disabled={busy} onClick={() => onLock(item)}>
            {item.isActive ? 'Khóa' : 'Mở khóa'}
          </button>
          <button type="button" className="dd-btn dd-btn-ghost" disabled={busy} onClick={() => onRole(item)}>Đổi vai trò</button>
          {onResetPassword && item.role === 'Admin' && (
            <button type="button" className="dd-btn dd-btn-ghost" disabled={busy} onClick={() => onResetPassword(item)}>Đặt lại mật khẩu</button>
          )}
          <button type="button" className="dd-btn dd-btn-danger" disabled={busy} onClick={() => onDelete(item)}>Xóa mềm</button>
        </div>
      </td>
    </tr>
  );
}

function EditDialog({ open, title, fields, value, onChange, onSubmit, onCancel, busy, error, children }) {
  if (!open) return null;
  return (
    <div className="dd-dialog-backdrop" role="presentation" onClick={event => { if (event.target === event.currentTarget && !busy) onCancel(); }}>
      <div className="dd-dialog" role="dialog" aria-modal="true" aria-label={title}>
        <h2>{title}</h2>
        <form onSubmit={event => { event.preventDefault(); if (!busy) onSubmit(); }}>
          {fields.map(field => (
            <label key={field.name} className="dd-field">
              <span>{field.label}</span>
              {field.type === 'select' ? (
                <select name={field.name} value={value[field.name] ?? ''} disabled={busy}
                  onChange={event => onChange({ ...value, [field.name]: event.target.value })}>
                  {field.options.map(option => <option key={option.value} value={option.value}>{option.label}</option>)}
                </select>
              ) : (
                <input name={field.name} type={field.type || 'text'} value={value[field.name] ?? ''}
                  min={field.min} max={field.max} maxLength={field.maxLength} required={field.required} disabled={busy}
                  onChange={event => onChange({ ...value, [field.name]: event.target.value })} />
              )}
            </label>
          ))}
          {children}
          {error && <p role="alert" className="api-error">{error}</p>}
          <div className="dd-dialog-actions">
            <button type="button" className="dd-btn dd-btn-ghost" disabled={busy} onClick={onCancel}>Hủy</button>
            <button type="submit" className="dd-btn" disabled={busy}>{busy ? 'Đang xử lý…' : 'Lưu thay đổi'}</button>
          </div>
        </form>
      </div>
    </div>
  );
}

// Trang dùng chung cho /admin/users (toàn hệ thống) và /admin/admins (cố định role Admin).
export default function AdminUsersPage({ onlyAdmin = false }) {
  const [query, setQuery] = useQueryState(onlyAdmin ? ADMIN_ALLOWED : USER_ALLOWED);
  const [data, setData] = useState(null);
  const [listError, setListError] = useState('');
  const [dialog, setDialog] = useState(null);
  const [form, setForm] = useState({});
  const [confirm, setConfirm] = useState(null);
  const [confirmForm, setConfirmForm] = useState({});
  const [notice, setNotice] = useState('');
  const [requestEpoch, setRequestEpoch] = useState(0);
  const { busy, error, setError, run } = useAdminRequest();

  const requestKey = JSON.stringify(apiParams(query));
  const [noticeKey, setNoticeKey] = useState(requestKey);
  const [debouncedKey, setDebouncedKey] = useState(requestKey);
  useEffect(() => {
    const timer = setTimeout(() => setDebouncedKey(requestKey), 300);
    return () => clearTimeout(timer);
  }, [requestKey]);

  // Hủy request cũ khi query đổi (AbortController); loading = chưa có dữ liệu cho request hiện tại.
  useEffect(() => {
    const controller = new AbortController();
    (onlyAdmin ? adminApi.admins : adminApi.users)(JSON.parse(debouncedKey), { signal: controller.signal })
      .then(result => {
        if (controller.signal.aborted) return;
        setData(result);
        setListError('');
        if (result.totalPages > 0 && result.page > result.totalPages) setQuery({ page: String(result.totalPages) });
      })
      .catch(err => { if (!controller.signal.aborted) setListError(staleOrAuthError(err, null)); });
    return () => controller.abort();
  }, [onlyAdmin, debouncedKey, requestEpoch, setQuery]);

  const refresh = () => { setNotice(''); setListError(''); setRequestEpoch(epoch => epoch + 1); };

  // Thao tác bất đồng bộ: luôn đọc lại dòng mới nhất theo id để lấy Version thực tế.
  const latestItem = async id => {
    const detail = await adminApi.user(id);
    return { ...detail };
  };

  const submitDialog = async () => {
    const action = async () => {
      const target = dialog.target;
      if (dialog.kind === 'detail') { setDialog(null); return; }
      if (dialog.kind === 'edit') {
        await adminApi.updateUser(target.id, {
          displayName: form.displayName, birthYear: form.birthYear ? Number(form.birthYear) : null,
          address: form.address || null, phoneNumber: form.phoneNumber || null,
          version: Number(target.version)
        });
      } else if (dialog.kind === 'create') {
        await adminApi.createAdmin({ displayName: form.displayName, email: form.email, password: form.password });
      } else if (dialog.kind === 'active') {
        await adminApi.setActive(target.id, { isActive: form.isActive, version: Number(target.version) });
      } else if (dialog.kind === 'role') {
        await adminApi.setRole(target.id, { role: form.role, version: Number(target.version) });
      } else if (dialog.kind === 'password') {
        const response = await adminApi.resetAdminPassword(target.id, { newPassword: form.newPassword, version: Number(target.version) });
        const warning = response?.data?.warning;
        if (warning === 'password_changed_mail_unavailable') {
          setDialog(null); refresh(); setNoticeKey(requestKey);
          setNotice('Đã đổi mật khẩu và thu hồi phiên, nhưng không gửi được email thông báo. Vui lòng báo cho người dùng qua kênh khác.');
          return;
        }
      }
      setDialog(null); refresh(); setNoticeKey(requestKey); setNotice('Thao tác đã được thực hiện.');
    };
    await run(action);
  };

  const openFor = async (kind, item) => {
    setError('');
    try {
      const current = kind === 'create' ? null : await latestItem(item.id);
      setDialog({ kind, target: current });
      if (kind === 'edit') setForm({
        displayName: current.displayName, birthYear: current.birthYear ?? '',
        address: current.address ?? '', phoneNumber: current.phoneNumber ?? ''
      });
      else if (kind === 'active') setForm({ isActive: !current.isActive });
      else if (kind === 'role') setForm({ role: current.role === 'Admin' ? 'User' : 'Admin' });
      else if (kind === 'create') setForm({ displayName: '', email: '', password: '' });
      else if (kind === 'password') setForm({ newPassword: '' });
    } catch (err) { setError(staleOrAuthError(err)); }
  };

  const submitConfirm = async () => {
    const { target, kind } = confirm;
    await run(async () => {
      const current = await latestItem(target.id);
      if (kind === 'delete') await adminApi.deleteUser(current.id, current.version);
      else if (kind === 'active') await adminApi.setActive(current.id, { isActive: !current.isActive, version: current.version });
      else if (kind === 'role') await adminApi.setRole(current.id, { role: confirmForm.role, version: current.version });
      setConfirm(null); refresh(); setNoticeKey(requestKey); setNotice('Thao tác đã được thực hiện.');
    });
  };


  return (
    <section className="dd-panel" aria-label={onlyAdmin ? 'Quản trị Admin' : 'Quản trị người dùng'}>
      <div className="dd-panel-head">
        <h1>{onlyAdmin ? 'Quản trị Admin' : 'Quản lý người dùng'}</h1>
        {onlyAdmin && <button type="button" className="dd-btn" disabled={busy} onClick={() => openFor('create')}>Thêm Admin</button>}
      </div>
      {notice && noticeKey === requestKey && <p role="status" className="dd-state">{notice}</p>}
      <ListToolbar query={query} onChange={setQuery}
        filters={onlyAdmin ? ADMIN_FILTERS : USER_FILTERS}
        sorts={USER_SORTS} />
      <AsyncState loading={!data || (debouncedKey !== requestKey && !listError)} error={listError} empty={data?.totalItems === 0} onRetry={refresh}>
        <div className="dd-table-wrap">
          <table className="dd-table">
            <thead><tr>
              <th>Tên hiển thị</th><th>Email</th><th>Vai trò</th><th>Trạng thái</th>
              <th>Xác minh</th><th>Ngày tạo</th><th>Thao tác</th>
            </tr></thead>
            <tbody>
              {data?.items.map(item => (
                <ActionRow key={item.id} item={item} busy={busy}
                  onDetail={row => openFor('detail', row)} onEdit={row => openFor('edit', row)}
                  onLock={row => openFor('active', row)} onRole={row => openFor('role', row)}
                  onDelete={row => setConfirm({ kind: 'delete', target: row })}
                  onResetPassword={onlyAdmin ? row => openFor('password', row) : null} />
              ))}
            </tbody>
          </table>
        </div>
        <Pagination page={data?.page} pageSize={data?.pageSize} totalItems={data?.totalItems}
          totalPages={data?.totalPages} onPage={page => setQuery({ page: String(page) })} />
      </AsyncState>

      <EditDialog key={dialog?.kind ?? "none"} open={Boolean(dialog) && ['edit', 'create', 'active', 'role', 'password', 'detail'].includes(dialog?.kind)}
        title={dialog?.kind === 'detail' ? `Chi tiết ${dialog?.target?.displayName}`
          : dialog?.kind === 'edit' ? `Chỉnh sửa ${dialog?.target?.displayName}`
          : dialog?.kind === 'create' ? 'Thêm Admin mới'
          : dialog?.kind === 'active' ? `${dialog?.target?.isActive ? 'Khóa' : 'Mở khóa'} ${dialog?.target?.displayName}`
          : dialog?.kind === 'role' ? `Đổi vai trò ${dialog?.target?.displayName}`
          : `Đặt lại mật khẩu ${dialog?.target?.displayName ?? ''}`}
        fields={dialog?.kind === 'edit' ? [
          { name: 'displayName', label: 'Tên hiển thị', required: true, minLength: 2, maxLength: 80 },
          { name: 'birthYear', label: 'Năm sinh', type: 'number', min: 1900, max: 2100 },
          { name: 'address', label: 'Địa chỉ', maxLength: 255 },
          { name: 'phoneNumber', label: 'Số điện thoại', maxLength: 20 },
        ] : dialog?.kind === 'create' ? [
          { name: 'displayName', label: 'Tên hiển thị', required: true, minLength: 2, maxLength: 80 },
          { name: 'email', label: 'Email', type: 'email', required: true, maxLength: 254 },
          { name: 'password', label: 'Mật khẩu', type: 'password', required: true, min: 12, maxLength: 128 },
        ] : dialog?.kind === 'active' ? [
          { name: 'isActive', label: 'Trạng thái mới', type: 'select', options: [
            { value: true, label: 'Hoạt động' }, { value: false, label: 'Đã khóa' }
          ] }
        ] : dialog?.kind === 'role' ? [
          { name: 'role', label: 'Vai trò mới', type: 'select', options: [
            { value: 'User', label: 'User' }, { value: 'Admin', label: 'Admin' }
          ] }
        ] : dialog?.kind === 'password' ? [
          { name: 'newPassword', label: 'Mật khẩu mới', type: 'password', required: true, min: 12, maxLength: 128 }
        ] : []}
        value={form} onChange={setForm} onSubmit={submitDialog}
        onCancel={() => { setDialog(null); setError(''); }} busy={busy} error={error}>
        {dialog?.kind === 'active' && (
          <p className="dd-dialog-hint">
            {dialog?.target?.isActive
              ? 'Khóa tài khoản sẽ thu hồi mọi phiên và token xác minh; mở khóa sau đó không khôi phục phiên cũ.'
              : 'Mở khóa cho phép đăng nhập lại; phiên cũ đã thu hồi không được phục hồi.'}
          </p>
        )}
        {dialog?.kind === 'role' && (
          <p className="dd-dialog-hint">Đổi vai trò sẽ thu hồi mọi phiên đăng nhập của tài khoản này ngay lập tức.</p>
        )}
      </EditDialog>

      {confirm && <div className="dd-dialog-backdrop" role="presentation" onClick={event => { if (event.target === event.currentTarget && !busy) { setConfirm(null); setError(''); } }}>
        <div className="dd-dialog" role="dialog" aria-modal="true" aria-label="Xác nhận thao tác quản trị">
          <h2>{confirm.kind === 'delete' ? `Xóa mềm ${confirm.target?.displayName}?`
            : confirm.kind === 'active' ? `${confirm.target?.isActive ? 'Khóa' : 'Mở khóa'} ${confirm.target?.displayName}?`
            : `Đổi vai trò ${confirm.target?.displayName}?`}</h2>
          <p>{confirm.kind === 'delete'
            ? 'Tài khoản sẽ bị khóa, mọi phiên và token xác minh bị thu hồi, không đăng nhập lại được. Bài viết và lịch sử vẫn giữ nguyên.'
            : confirm.kind === 'active'
              ? (confirm.target?.isActive ? 'Tài khoản sẽ bị khóa, mọi phiên và token xác minh bị thu hồi. Mở khóa sau đó không khôi phục phiên cũ.'
                : 'Tài khoản sẽ mở khóa để đăng nhập lại; mọi phiên cũ không được phục hồi.')
              : 'Vai trò thay đổi sẽ thu hồi mọi phiên của tài khoản này ngay lập tức.'}</p>
          {confirm.kind === 'role' && (
            <label className="dd-field">
              <span>Vai trò mới</span>
              <select value={confirmForm.role ?? ''} disabled={busy}
                onChange={event => setConfirmForm({ role: event.target.value })}>
                <option value="User">User</option><option value="Admin">Admin</option>
              </select>
            </label>
          )}
          {error && <p role="alert" className="api-error">{error}</p>}
          <div className="dd-dialog-actions">
            <button type="button" className="dd-btn dd-btn-ghost" disabled={busy} onClick={() => { setConfirm(null); setError(''); }}>Hủy</button>
            <button type="button" className="dd-btn dd-btn-danger" disabled={busy} onClick={submitConfirm}>
              {busy ? 'Đang xử lý…' : 'Xác nhận'}
            </button>
          </div>
        </div>
      </div>}
    </section>
  );
}

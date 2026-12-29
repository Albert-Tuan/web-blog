import { useEffect, useState } from 'react';
import { categoriesApi } from '../../api/posts';
import { apiError } from '../../api/client';
import { useUrlQuery } from '../../hooks/useUrlQuery';
import { AsyncState, ConfirmDialog, ListToolbar, Pagination } from '../../shared';

const ALLOWED = ['search', 'hasPosts', 'sortBy', 'sortOrder', 'page', 'pageSize'];
const FILTERS = [
  {
    key: 'hasPosts',
    label: 'Bài viết',
    options: [
      { value: 'true', label: 'Đang có bài' },
      { value: 'false', label: 'Chưa có bài' },
    ],
  },
];
const SORTS = [
  { value: 'name|asc', label: 'Tên A–Z' },
  { value: 'name|desc', label: 'Tên Z–A' },
  { value: 'postCount|desc', label: 'Nhiều bài nhất' },
  { value: 'postCount|asc', label: 'Ít bài nhất' },
];

export default function AdminCategoriesPage() {
  const { query, onChange, onPage, requestKey } = useUrlQuery(ALLOWED, 'name|asc');
  const [data, setData] = useState(null);
  const [error, setError] = useState('');
  const [notice, setNotice] = useState('');
  const [actionError, setActionError] = useState('');
  const [dialog, setDialog] = useState(null);
  const [form, setForm] = useState({ name: '', description: '' });
  const [confirmDelete, setConfirmDelete] = useState(null);
  const [busy, setBusy] = useState(false);
  const [epoch, setEpoch] = useState(0);

  useEffect(() => {
    const controller = new AbortController();
    categoriesApi.adminList(JSON.parse(requestKey), controller.signal)
      .then(result => {
        if (controller.signal.aborted) return;
        setData(result);
        setError('');
        if (result.totalPages > 0 && result.page > result.totalPages) onPage(result.totalPages);
      })
      .catch(err => {
        if (!controller.signal.aborted) setError(apiError(err));
      });
    return () => controller.abort();
  }, [requestKey, epoch, onPage]);

  async function saveCategory(event) {
    event.preventDefault();
    if (busy) return;
    setBusy(true);
    setActionError('');
    setNotice('');
    try {
      if (dialog.mode === 'create') {
        await categoriesApi.adminCreate({ name: form.name, description: form.description });
        setNotice(`Đã tạo danh mục “${form.name.trim()}”.`);
      } else {
        await categoriesApi.adminUpdate(dialog.item.id, {
          name: form.name,
          description: form.description,
          version: dialog.item.version,
        });
        setNotice(`Đã cập nhật danh mục “${form.name.trim()}”.`);
      }
      setDialog(null);
      setEpoch(v => v + 1);
    } catch (err) {
      setActionError(apiError(err));
      setConfirmDelete(null);
    } finally {
      setBusy(false);
    }
  }

  async function handleDelete() {
    if (!confirmDelete || busy) return;
    setBusy(true);
    setActionError('');
    setNotice('');
    try {
      await categoriesApi.adminRemove(confirmDelete.id, confirmDelete.version);
      setNotice(`Đã xóa danh mục “${confirmDelete.name}”.`);
      setConfirmDelete(null);
      setEpoch(v => v + 1);
    } catch (err) {
      setActionError(apiError(err));
      setConfirmDelete(null);
    } finally {
      setBusy(false);
    }
  }

  return (
    <section className="dd-panel" aria-label="Quản lý danh mục">
      <div className="dd-panel-head">
        <h1>Quản lý danh mục</h1>
        <button
          type="button"
          className="dd-btn dd-btn-primary"
          onClick={() => {
            setActionError('');
            setForm({ name: '', description: '' });
            setDialog({ mode: 'create', item: null });
          }}
        >
          ＋ Thêm danh mục
        </button>
      </div>

      {notice && <p role="status" className="dd-state">{notice}</p>}
      {actionError && !dialog && <p role="alert" className="api-error">{actionError}</p>}

      <ListToolbar query={query} onChange={onChange} filters={FILTERS} sorts={SORTS} />

      <AsyncState
        loading={!data && !error}
        error={error}
        empty={data?.totalItems === 0}
        onRetry={() => { setError(''); setEpoch(v => v + 1); }}
      >
        <div className="dd-table-wrap">
          <table className="dd-table">
            <thead>
              <tr>
                <th>ID</th>
                <th>Tên danh mục</th>
                <th>Mô tả</th>
                <th>Số bài (chưa xóa)</th>
                <th>Version</th>
                <th>Thao tác</th>
              </tr>
            </thead>
            <tbody>
              {data?.items.map(cat => (
                <tr key={cat.id}>
                  <td>{cat.id}</td>
                  <td><strong>{cat.name}</strong></td>
                  <td>{cat.description || '—'}</td>
                  <td>{cat.postCount}</td>
                  <td>v{cat.version}</td>
                  <td>
                    <div className="post-actions" style={{ margin: 0 }}>
                      <button
                        type="button"
                        className="dd-btn dd-btn-ghost"
                        onClick={() => {
                          setActionError('');
                          setForm({ name: cat.name, description: cat.description || '' });
                          setDialog({ mode: 'edit', item: cat });
                        }}
                      >
                        Sửa
                      </button>
                      <button
                        type="button"
                        className="dd-btn dd-btn-danger"
                        disabled={cat.id === 1}
                        title={cat.id === 1 ? 'Danh mục mặc định được bảo vệ' : undefined}
                        onClick={() => { setActionError(''); setConfirmDelete(cat); }}
                      >
                        Xóa
                      </button>
                    </div>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>

        <Pagination
          page={data?.page}
          pageSize={data?.pageSize}
          totalItems={data?.totalItems}
          totalPages={data?.totalPages}
          onPage={onPage}
        />
      </AsyncState>

      {dialog && (
        <div
          className="dd-dialog-backdrop"
          role="presentation"
          onClick={event => { if (event.target === event.currentTarget && !busy) setDialog(null); }}
        >
          <div className="dd-dialog" role="dialog" aria-modal="true" aria-label={dialog.mode === 'create' ? 'Thêm danh mục' : 'Sửa danh mục'}>
            <h2>{dialog.mode === 'create' ? 'Thêm danh mục mới' : `Sửa danh mục #${dialog.item.id}`}</h2>
            <form onSubmit={saveCategory}>
              <label className="dd-field">
                <span>Tên danh mục (2–80 ký tự)</span>
                <input
                  required
                  minLength={2}
                  maxLength={80}
                  disabled={busy}
                  value={form.name}
                  onChange={event => setForm({ ...form, name: event.target.value })}
                />
              </label>
              <label className="dd-field" style={{ marginTop: '0.75rem' }}>
                <span>Mô tả (tối đa 300 ký tự)</span>
                <input
                  maxLength={300}
                  disabled={busy}
                  value={form.description}
                  onChange={event => setForm({ ...form, description: event.target.value })}
                />
              </label>
              {actionError && <p role="alert" className="api-error">{actionError}</p>}
              <div className="dd-dialog-actions">
                <button type="button" className="dd-btn dd-btn-ghost" disabled={busy} onClick={() => setDialog(null)}>Hủy</button>
                <button type="submit" className="dd-btn dd-btn-primary" disabled={busy}>
                  {busy ? 'Đang lưu…' : 'Lưu danh mục'}
                </button>
              </div>
            </form>
          </div>
        </div>
      )}

      <ConfirmDialog
        open={Boolean(confirmDelete)}
        title={`Xóa danh mục “${confirmDelete?.name ?? ''}”?`}
        message="Danh mục chỉ xóa được khi không còn bài viết nào (kể cả tham chiếu lịch sử)."
        busy={busy}
        onCancel={() => setConfirmDelete(null)}
        onConfirm={handleDelete}
      />
    </section>
  );
}

import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { commentsApi, formatDateTime } from '../../api/posts';
import { apiError } from '../../api/client';
import { useUrlQuery } from '../../hooks/useUrlQuery';
import { AsyncState, ConfirmDialog, ListToolbar, Pagination } from '../../shared';

const ALLOWED = ['search', 'postId', 'fromDate', 'sortBy', 'sortOrder', 'page', 'pageSize'];
const FILTERS = [
  { key: 'postId', label: 'Mã bài viết', type: 'number', min: 1, placeholder: 'VD: 1' },
  { key: 'fromDate', label: 'Từ ngày (UTC)', type: 'date' },
];
const SORTS = [
  { value: 'createdAt|desc', label: 'Mới nhất trước' },
  { value: 'createdAt|asc', label: 'Cũ nhất trước' },
  { value: 'updatedAt|desc', label: 'Cập nhật gần nhất' },
  { value: 'updatedAt|asc', label: 'Cập nhật cũ nhất' },
];

export default function AdminCommentsPage() {
  const { query, page, onChange, onPage, requestKey } = useUrlQuery(ALLOWED, 'createdAt|desc');
  const [data, setData] = useState(null);
  const [error, setError] = useState('');
  const [actionError, setActionError] = useState('');
  const [notice, setNotice] = useState('');
  const [confirmDelete, setConfirmDelete] = useState(null);
  const [busy, setBusy] = useState(false);
  const [epoch, setEpoch] = useState(0);

  useEffect(() => {
    const controller = new AbortController();
    commentsApi.adminList(JSON.parse(requestKey), controller.signal)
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

  async function handleDelete() {
    if (!confirmDelete || busy) return;
    setBusy(true);
    setActionError('');
    setNotice('');
    try {
      await commentsApi.remove(confirmDelete.id, confirmDelete.version);
      setNotice(`Đã xóa bình luận #${confirmDelete.id}.`);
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
    <section className="dd-panel" aria-label="Quản lý bình luận">
      <h1>Quản lý bình luận</h1>
      {notice && <p role="status" className="dd-state">{notice}</p>}
      {actionError && <p role="alert" className="api-error">{actionError}</p>}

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
                <th>Bài viết</th>
                <th>Tác giả</th>
                <th>Nội dung</th>
                <th>Thời gian</th>
                <th>Thao tác</th>
              </tr>
            </thead>
            <tbody>
              {data?.items.map(comment => (
                <tr key={comment.id}>
                  <td>#{comment.id}</td>
                  <td>
                    <Link to={`/blog/${comment.postId}`}>Bài #{comment.postId}</Link>
                  </td>
                  <td>{comment.authorName}</td>
                  <td style={{ maxWidth: 420, whiteSpace: 'pre-wrap' }}>{comment.body}</td>
                  <td>{formatDateTime(comment.createdAt)} · v{comment.version}</td>
                  <td>
                    <button
                      type="button"
                      className="dd-btn dd-btn-danger"
                      onClick={() => { setActionError(''); setConfirmDelete(comment); }}
                    >
                      Xóa
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>

        <Pagination
          page={page}
          pageSize={data?.pageSize}
          totalItems={data?.totalItems}
          totalPages={data?.totalPages}
          onPage={onPage}
        />
      </AsyncState>

      <ConfirmDialog
        open={Boolean(confirmDelete)}
        title={`Xóa bình luận #${confirmDelete?.id ?? ''}?`}
        message={`Xóa bình luận của “${confirmDelete?.authorName ?? ''}”? Thao tác này sẽ ẩn bình luận khỏi bài viết.`}
        busy={busy}
        onCancel={() => setConfirmDelete(null)}
        onConfirm={handleDelete}
      />
    </section>
  );
}

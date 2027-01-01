import { useEffect, useMemo, useState } from 'react';
import { Link, useLocation } from 'react-router-dom';
import { commentsApi, formatDateTime } from '../../api/posts';
import { apiError } from '../../api/client';
import { useAuth } from '../../auth/AuthContext';
import { useUrlQuery } from '../../hooks/useUrlQuery';
import { AsyncState, ConfirmDialog, ListToolbar, Pagination } from '../../shared';

const COMMENT_ALLOWED = ['cSearch', 'cFrom', 'cMine', 'cSort', 'cPage'];
const COMMENT_SORTS = [
  { value: 'createdAt|desc', label: 'Mới nhất trước' },
  { value: 'createdAt|asc', label: 'Cũ nhất trước' },
  { value: 'updatedAt|desc', label: 'Cập nhật gần nhất' },
  { value: 'updatedAt|asc', label: 'Cập nhật cũ nhất' },
];

export default function PostComments({ postId }) {
  const location = useLocation();
  const { isAuthenticated } = useAuth();
  const [data, setData] = useState(null);
  const [error, setError] = useState('');
  const [epoch, setEpoch] = useState(0);

  const [newBody, setNewBody] = useState('');
  const [submitting, setSubmitting] = useState(false);
  const [submitError, setSubmitError] = useState('');

  const [editing, setEditing] = useState(null);
  const [editError, setEditError] = useState('');
  const [confirmDelete, setConfirmDelete] = useState(null);
  const [actionBusy, setActionBusy] = useState(false);
  const [actionError, setActionError] = useState('');

  // Dùng query URL thông qua useUrlQuery chuẩn (prefix chung hay trực tiếp với param chuẩn của bình luận).
  const { query, apiParams, onChange, onPage } = useUrlQuery(
    ['search', 'fromDate', 'mine', 'sortBy', 'sortOrder', 'page', 'pageSize'],
    'createdAt|desc',
  );
  const _unused = COMMENT_ALLOWED;
  void _unused;

  const filters = useMemo(() => {
    const base = [{ key: 'fromDate', label: 'Từ ngày (UTC)', type: 'date' }];
    if (isAuthenticated) {
      base.push({
        key: 'mine',
        label: 'Phạm vi',
        options: [{ value: 'true', label: 'Bình luận của tôi' }],
      });
    }
    return base;
  }, [isAuthenticated]);

  const requestKey = JSON.stringify(apiParams);

  useEffect(() => {
    const controller = new AbortController();
    commentsApi.listForPost(postId, JSON.parse(requestKey), controller.signal)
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
  }, [postId, requestKey, epoch, onPage]);

  async function handleCreate(event) {
    event.preventDefault();
    if (submitting) return;
    setSubmitting(true);
    setSubmitError('');
    try {
      await commentsApi.create(postId, { body: newBody });
      setNewBody('');
      setEpoch(v => v + 1);
    } catch (err) {
      setSubmitError(apiError(err));
    } finally {
      setSubmitting(false);
    }
  }

  async function handleSaveEdit(event) {
    event.preventDefault();
    if (!editing || actionBusy) return;
    setActionBusy(true);
    setEditError('');
    try {
      await commentsApi.update(editing.id, { body: editing.body, version: editing.version });
      setEditing(null);
      setEpoch(v => v + 1);
    } catch (err) {
      setEditError(apiError(err));
    } finally {
      setActionBusy(false);
    }
  }

  async function handleConfirmDelete() {
    if (!confirmDelete || actionBusy) return;
    setActionBusy(true);
    setActionError('');
    try {
      await commentsApi.remove(confirmDelete.id, confirmDelete.version);
      setConfirmDelete(null);
      setEpoch(v => v + 1);
    } catch (err) {
      setActionError(apiError(err));
    } finally {
      setActionBusy(false);
    }
  }

  return (
    <section className="dd-comments-section" aria-label="Bình luận bài viết">
      <h2>💬 Bình luận</h2>

      {isAuthenticated ? (
        <form className="post-editor" style={{ margin: '1rem 0' }} onSubmit={handleCreate}>
          <label htmlFor="comment-body">Viết bình luận (1–2000 ký tự)</label>
          <textarea
            id="comment-body"
            rows={3}
            maxLength={2000}
            required
            disabled={submitting}
            value={newBody}
            onChange={event => setNewBody(event.target.value)}
            placeholder="Chia sẻ suy nghĩ của bạn về bài viết này…"
          />
          {submitError && <p role="alert" className="api-error">{submitError}</p>}
          <div className="post-actions">
            <button type="submit" disabled={submitting}>
              {submitting ? 'Đang gửi…' : 'Gửi bình luận'}
            </button>
          </div>
        </form>
      ) : (
        <p className="auth-hint">
          <Link to="/login" state={{ from: location.pathname + location.search }}>Đăng nhập</Link> để tham gia bình luận.
        </p>
      )}

      <ListToolbar query={query} onChange={onChange} filters={filters} sorts={COMMENT_SORTS} />
      {actionError && <p role="alert" className="api-error">{actionError}</p>}

      <AsyncState
        loading={!data && !error}
        error={error}
        empty={data?.totalItems === 0}
        onRetry={() => { setError(''); setEpoch(v => v + 1); }}
      >
        <ul className="dd-comment-list">
          {data?.items.map(comment => (
            <li key={comment.id} className="dd-comment-item">
              <div className="dd-comment-meta">
                <strong>👤 {comment.authorName}</strong>
                <span>{formatDateTime(comment.createdAt)} · v{comment.version}</span>
              </div>

              {editing?.id === comment.id ? (
                <form onSubmit={handleSaveEdit}>
                  <textarea
                    rows={3}
                    maxLength={2000}
                    required
                    disabled={actionBusy}
                    value={editing.body}
                    onChange={event => setEditing({ ...editing, body: event.target.value })}
                  />
                  {editError && <p role="alert" className="api-error">{editError}</p>}
                  <div className="post-actions">
                    <button type="submit" disabled={actionBusy}>{actionBusy ? 'Đang lưu…' : 'Lưu'}</button>
                    <button type="button" className="dd-btn dd-btn-ghost" disabled={actionBusy} onClick={() => setEditing(null)}>Hủy</button>
                  </div>
                </form>
              ) : (
                <>
                  <p className="dd-comment-body">{comment.body}</p>
                  {(comment.canEdit || comment.canDelete) && (
                    <div className="post-actions" style={{ marginTop: '0.5rem', marginBottom: 0 }}>
                      {comment.canEdit && (
                        <button
                          type="button"
                          className="dd-btn dd-btn-ghost"
                          onClick={() => {
                            setEditError('');
                            setEditing({ id: comment.id, body: comment.body, version: comment.version });
                          }}
                        >
                          Sửa
                        </button>
                      )}
                      {comment.canDelete && (
                        <button
                          type="button"
                          className="dd-btn dd-btn-danger"
                          onClick={() => {
                            setActionError('');
                            setConfirmDelete(comment);
                          }}
                        >
                          Xóa
                        </button>
                      )}
                    </div>
                  )}
                </>
              )}
            </li>
          ))}
        </ul>

        <Pagination
          page={data?.page}
          pageSize={data?.pageSize}
          totalItems={data?.totalItems}
          totalPages={data?.totalPages}
          onPage={onPage}
        />
      </AsyncState>

      <ConfirmDialog
        open={Boolean(confirmDelete)}
        title="Xóa bình luận?"
        message={`Xóa bình luận của “${confirmDelete?.authorName ?? ''}”? Bình luận sẽ bị ẩn khỏi bài viết.`}
        busy={actionBusy}
        onCancel={() => setConfirmDelete(null)}
        onConfirm={handleConfirmDelete}
      />
    </section>
  );
}

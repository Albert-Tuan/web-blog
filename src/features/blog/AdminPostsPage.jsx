import { useEffect, useMemo, useState } from 'react';
import { Link } from 'react-router-dom';
import { categoriesApi, formatDateTime, formatPostDate, formatPublicAuthor, postsApi } from '../../api/posts';
import { apiError } from '../../api/client';
import { useUrlQuery } from '../../hooks/useUrlQuery';
import { AsyncState, ConfirmDialog, ListToolbar, Pagination } from '../../shared';
import PostPreviewModal from './PostPreviewModal';

const ALLOWED = ['search', 'status', 'categoryId', 'isPremium', 'tag', 'sortBy', 'sortOrder', 'page', 'pageSize'];
const SORTS = [
  { value: 'updatedAt|desc', label: 'Cập nhật gần nhất' },
  { value: 'updatedAt|asc', label: 'Cập nhật cũ nhất' },
  { value: 'publishedAt|desc', label: 'Xuất bản mới nhất' },
  { value: 'publishedAt|asc', label: 'Xuất bản cũ nhất' },
  { value: 'title|asc', label: 'Tiêu đề A–Z' },
  { value: 'title|desc', label: 'Tiêu đề Z–A' },
];

export default function AdminPostsPage() {
  const { query, page, onChange, onPage, requestKey } = useUrlQuery(ALLOWED, 'updatedAt|desc');
  const [data, setData] = useState(null);
  const [categories, setCategories] = useState([]);
  const [error, setError] = useState('');
  const [actionError, setActionError] = useState('');
  const [notice, setNotice] = useState('');
  const [preview, setPreview] = useState(null);
  const [confirm, setConfirm] = useState(null);
  const [busy, setBusy] = useState(false);
  const [epoch, setEpoch] = useState(0);

  useEffect(() => {
    const controller = new AbortController();
    categoriesApi.adminList({ page: 1, pageSize: 50, sortBy: 'name', sortOrder: 'asc' }, controller.signal)
      .then(res => { if (!controller.signal.aborted) setCategories(res.items || []); })
      .catch(() => {});
    return () => controller.abort();
  }, []);

  useEffect(() => {
    const controller = new AbortController();
    postsApi.adminList(JSON.parse(requestKey), controller.signal)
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

  const filters = useMemo(() => [
    {
      key: 'status',
      label: 'Trạng thái',
      options: [
        { value: 'Draft', label: 'Bản nháp (Draft)' },
        { value: 'Published', label: 'Công khai (Published)' },
        { value: 'Hidden', label: 'Đã ẩn (Hidden)' },
      ],
    },
    {
      key: 'categoryId',
      label: 'Danh mục',
      options: categories.map(c => ({ value: String(c.id), label: c.name })),
    },
    {
      key: 'isPremium',
      label: 'Loại bài',
      options: [
        { value: 'false', label: 'Miễn phí' },
        { value: 'true', label: 'Premium' },
      ],
    },
    { key: 'tag', label: 'Thẻ', type: 'text', placeholder: 'Lọc theo tag…' },
  ], [categories]);

  async function openPreview(id) {
    setActionError('');
    try {
      const detail = await postsApi.adminGet(id);
      setPreview(detail);
    } catch (err) {
      setActionError(apiError(err));
    }
  }

  async function togglePremium(post) {
    if (busy) return;
    setBusy(true);
    setActionError('');
    setNotice('');
    try {
      await postsApi.adminSetPremium(post.id, { isPremium: !post.isPremium, version: post.version });
      setNotice(`Đã cập nhật trạng thái Premium cho “${post.title}”.`);
      setEpoch(v => v + 1);
    } catch (err) {
      setActionError(apiError(err));
      setConfirm(null);
    } finally {
      setBusy(false);
    }
  }

  async function handleConfirm() {
    if (!confirm || busy) return;
    setBusy(true);
    setActionError('');
    setNotice('');
    try {
      if (confirm.kind === 'delete') {
        await postsApi.adminRemove(confirm.post.id, confirm.post.version);
        setNotice(`Đã xóa mềm bài viết “${confirm.post.title}”.`);
      } else if (confirm.kind === 'visibility') {
        const nextHidden = confirm.post.status !== 'Hidden';
        await postsApi.adminSetVisibility(confirm.post.id, { hidden: nextHidden, version: confirm.post.version });
        setNotice(nextHidden ? `Đã ẩn bài viết “${confirm.post.title}”.` : `Đã hiện lại bài viết “${confirm.post.title}”.`);
      }
      setConfirm(null);
      setEpoch(v => v + 1);
    } catch (err) {
      setActionError(apiError(err));
      setConfirm(null);
    } finally {
      setBusy(false);
    }
  }

  return (
    <section className="dd-panel" aria-label="Quản trị bài viết">
      <div className="dd-panel-head">
        <h1>Quản lý bài viết</h1>
        <Link to="/blog/new" className="dd-btn dd-btn-primary">Tạo bài viết mới</Link>
      </div>

      {notice && <p role="status" className="dd-state">{notice}</p>}
      {actionError && <p role="alert" className="api-error">{actionError}</p>}

      <ListToolbar query={query} onChange={onChange} filters={filters} sorts={SORTS} />

      <AsyncState
        loading={!data && !error}
        error={error}
        empty={data?.totalItems === 0}
        onRetry={() => { setError(''); setEpoch(v => v + 1); }}
      >
        <div className="dd-table-wrap">
          <table className="dd-table dd-posts-table">
            <thead>
              <tr>
                <th>Tiêu đề</th>
                <th>Tác giả</th>
                <th>Danh mục</th>
                <th>Trạng thái</th>
                <th>Loại</th>
                <th>Xuất bản</th>
                <th>Cập nhật</th>
                <th>Thao tác</th>
              </tr>
            </thead>
            <tbody>
              {data?.items.map(post => (
                <tr key={post.id}>
                  <td className="dd-cell-title" data-label="Tiêu đề">
                    <span className="dd-posts-title" title={post.title}>{post.title}</span>
                    {post.tags?.length > 0 && <div className="post-meta">{post.tags.join(', ')}</div>}
                  </td>
                  <td data-label="Tác giả">{formatPublicAuthor(post.author, post.authorId)}</td>
                  <td data-label="Danh mục">{post.categoryName}</td>
                  <td data-label="Trạng thái"><span className="dd-badge dd-badge-muted">{post.status}</span></td>
                  <td data-label="Loại">{post.isPremium ? <span className="dd-badge dd-badge-premium">Premium</span> : 'Miễn phí'}</td>
                  <td data-label="Xuất bản">{formatPostDate(post.publishedAt)}</td>
                  <td data-label="Cập nhật">{formatDateTime(post.updatedAt)} · v{post.version}</td>
                  <td className="dd-cell-actions" data-label="Thao tác">
                    <div className="post-actions dd-row-actions">
                      <button type="button" className="dd-btn dd-btn-ghost" disabled={busy} onClick={() => openPreview(post.id)}>
                        Xem trước
                      </button>
                      <Link to={`/blog/${post.id}/edit`} className="dd-btn dd-btn-ghost">Sửa</Link>
                      {post.status !== 'Draft' && (
                        <button
                          type="button"
                          className="dd-btn dd-btn-ghost"
                          disabled={busy}
                          onClick={() => { setActionError(''); setConfirm({ kind: 'visibility', post }); }}
                        >
                          {post.status === 'Hidden' ? 'Hiện lại' : 'Ẩn bài'}
                        </button>
                      )}
                      <button
                        type="button"
                        className="dd-btn dd-btn-ghost"
                        disabled={busy}
                        onClick={() => togglePremium(post)}
                      >
                        {post.isPremium ? 'Gỡ Premium' : 'Đặt Premium'}
                      </button>
                      <button
                        type="button"
                        className="dd-btn dd-btn-danger"
                        disabled={busy}
                        onClick={() => { setActionError(''); setConfirm({ kind: 'delete', post }); }}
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
          page={page}
          pageSize={data?.pageSize}
          totalItems={data?.totalItems}
          totalPages={data?.totalPages}
          onPage={onPage}
        />
      </AsyncState>

      <PostPreviewModal post={preview} onClose={() => setPreview(null)} />

      <ConfirmDialog
        open={Boolean(confirm)}
        title={confirm?.kind === 'delete'
          ? `Xóa bài viết “${confirm?.post?.title ?? ''}”?`
          : confirm?.post?.status === 'Hidden'
            ? `Hiện lại bài viết “${confirm?.post?.title ?? ''}”?`
            : `Ẩn bài viết “${confirm?.post?.title ?? ''}”?`}
        message={confirm?.kind === 'delete'
          ? 'Bài viết sẽ bị xóa mềm; mọi đường dẫn công khai và bình luận con sẽ không còn hiển thị.'
          : confirm?.post?.status === 'Hidden'
            ? 'Bài viết sẽ được hiển thị lại công khai (giữ nguyên mốc xuất bản ban đầu).'
            : 'Bài viết sẽ bị ẩn khỏi danh sách, tìm kiếm và URL công khai.'}
        busy={busy}
        onCancel={() => setConfirm(null)}
        onConfirm={handleConfirm}
      />
    </section>
  );
}

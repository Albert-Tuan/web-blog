import { useEffect, useMemo, useState } from 'react';
import { Link } from 'react-router-dom';
import { categoriesApi, formatDateTime, formatPostDate, postsApi } from '../../api/posts';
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

export default function AccountPostsPage() {
  const { query, page, onChange, onPage, requestKey } = useUrlQuery(ALLOWED, 'updatedAt|desc');
  const [data, setData] = useState(null);
  const [categories, setCategories] = useState([]);
  const [error, setError] = useState('');
  const [actionError, setActionError] = useState('');
  const [preview, setPreview] = useState(null);
  const [confirmDelete, setConfirmDelete] = useState(null);
  const [busy, setBusy] = useState(false);
  const [epoch, setEpoch] = useState(0);

  useEffect(() => {
    const controller = new AbortController();
    categoriesApi.list({ page: 1, pageSize: 50, sortBy: 'name', sortOrder: 'asc' }, controller.signal)
      .then(res => { if (!controller.signal.aborted) setCategories(res.items || []); })
      .catch(() => {});
    return () => controller.abort();
  }, []);

  useEffect(() => {
    const controller = new AbortController();
    postsApi.listMine(JSON.parse(requestKey), controller.signal)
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
        { value: 'Published', label: 'Đã xuất bản' },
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

  async function openPrivatePreview(id) {
    setActionError('');
    try {
      const detail = await postsApi.getMine(id);
      setPreview(detail);
    } catch (err) {
      setActionError(apiError(err));
    }
  }

  async function handleDelete() {
    if (!confirmDelete || busy) return;
    setBusy(true);
    setActionError('');
    try {
      await postsApi.remove(confirmDelete.id, confirmDelete.version);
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
    <main className="main-content dd-blog-page">
      <div className="container">
        <div className="dd-panel-head">
          <h1>Bài viết của tôi</h1>
          <Link to="/blog/new" className="dd-btn dd-btn-primary">Viết bài mới</Link>
        </div>

        <ListToolbar query={query} onChange={onChange} filters={filters} sorts={SORTS} />
        {actionError && <p role="alert" className="api-error">{actionError}</p>}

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
                    <td data-label="Danh mục">{post.categoryName}</td>
                    <td data-label="Trạng thái"><span className="dd-badge dd-badge-muted">{post.status}</span></td>
                    <td data-label="Loại">{post.isPremium ? <span className="dd-badge dd-badge-premium">Premium</span> : 'Miễn phí'}</td>
                    <td data-label="Xuất bản">{formatPostDate(post.publishedAt)}</td>
                    <td data-label="Cập nhật">{formatDateTime(post.updatedAt)} · v{post.version}</td>
                    <td className="dd-cell-actions" data-label="Thao tác">
                      <div className="post-actions dd-row-actions">
                        <button type="button" className="dd-btn dd-btn-ghost" onClick={() => openPrivatePreview(post.id)}>
                          Xem riêng
                        </button>
                        {post.status === 'Published' && (
                          <Link to={`/blog/${post.id}`} className="dd-btn dd-btn-ghost">Trang công khai</Link>
                        )}
                        {post.canEdit && (
                          <Link to={`/blog/${post.id}/edit`} className="dd-btn dd-btn-ghost">Sửa</Link>
                        )}
                        {post.canDelete && (
                          <button
                            type="button"
                            className="dd-btn dd-btn-danger"
                            onClick={() => { setActionError(''); setConfirmDelete(post); }}
                          >
                            Xóa
                          </button>
                        )}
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
          open={Boolean(confirmDelete)}
          title="Xóa bài viết?"
          message={`Xóa bài viết “${confirmDelete?.title ?? ''}”? Bài viết và bình luận con sẽ không còn hiển thị công khai.`}
          busy={busy}
          onCancel={() => setConfirmDelete(null)}
          onConfirm={handleDelete}
        />
      </div>
    </main>
  );
}

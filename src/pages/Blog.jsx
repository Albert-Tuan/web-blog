import { useEffect, useMemo, useState } from 'react';
import { Link } from 'react-router-dom';
import { categoriesApi, postsApi } from '../api/posts';
import { apiError } from '../api/client';
import PostCard from '../components/PostCard';
import { useUrlQuery } from '../hooks/useUrlQuery';
import { AsyncState, ListToolbar, Pagination } from '../shared';

const ALLOWED = ['search', 'categoryId', 'tag', 'isPremium', 'sortBy', 'sortOrder', 'page', 'pageSize'];
const SORTS = [
  { value: 'publishedAt|desc', label: 'Mới xuất bản' },
  { value: 'publishedAt|asc', label: 'Cũ nhất trước' },
  { value: 'title|asc', label: 'Tiêu đề A–Z' },
  { value: 'title|desc', label: 'Tiêu đề Z–A' },
];

function Blog() {
  const { query, onChange, onPage, requestKey } = useUrlQuery(ALLOWED, 'publishedAt|desc');
  const [data, setData] = useState(null);
  const [categories, setCategories] = useState([]);
  const [error, setError] = useState('');
  const [epoch, setEpoch] = useState(0);

  useEffect(() => {
    const controller = new AbortController();
    categoriesApi.list({ page: 1, pageSize: 50, sortBy: 'name', sortOrder: 'asc' }, controller.signal)
      .then(result => { if (!controller.signal.aborted) setCategories(result.items || []); })
      .catch(() => {});
    return () => controller.abort();
  }, []);

  useEffect(() => {
    const controller = new AbortController();
    postsApi.list(JSON.parse(requestKey), controller.signal)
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
      key: 'categoryId',
      label: 'Danh mục',
      options: categories.map(cat => ({ value: String(cat.id), label: `${cat.name} (${cat.postCount})` })),
    },
    {
      key: 'tag',
      label: 'Thẻ (Tag)',
      type: 'text',
      placeholder: 'Nhập tên tag…',
    },
    {
      key: 'isPremium',
      label: 'Loại bài',
      options: [
        { value: 'false', label: 'Miễn phí' },
        { value: 'true', label: 'Premium' },
      ],
    },
  ], [categories]);

  return (
    <main className="main-content dd-blog-page">
      <div className="container">
        <section className="page-header">
          <div className="dd-panel-head">
            <div>
              <h1>📝 Tất cả bài viết</h1>
              <p className="subtitle">
                {data ? `${data.totalItems} bài viết phù hợp` : 'Đang tải danh sách bài viết…'}
              </p>
            </div>
            <Link to="/blog/new" className="dd-btn dd-btn-primary">＋ Tạo bài viết</Link>
          </div>
        </section>

        <ListToolbar query={query} onChange={onChange} filters={filters} sorts={SORTS} />

        {(query.categoryId || query.tag || query.isPremium) && (
          <div className="dd-active-filter">
            <span>Đang lọc:</span>
            {query.categoryId && (
              <span className="dd-cat-pill">
                Danh mục: {categories.find(c => String(c.id) === String(query.categoryId))?.name ?? `#${query.categoryId}`}
              </span>
            )}
            {query.tag && <span className="tag">Tag: {query.tag}</span>}
            {query.isPremium && <span className="dd-badge dd-badge-premium">{query.isPremium === 'true' ? 'Premium' : 'Miễn phí'}</span>}
          </div>
        )}

        <AsyncState
          loading={!data && !error}
          error={error}
          empty={data?.totalItems === 0}
          onRetry={() => { setError(''); setEpoch(v => v + 1); }}
        >
          <div className="blog-grid">
            {data?.items.map(post => (
              <PostCard key={post.id} post={post} />
            ))}
          </div>

          <Pagination
            page={data?.page}
            pageSize={data?.pageSize}
            totalItems={data?.totalItems}
            totalPages={data?.totalPages}
            onPage={onPage}
          />
        </AsyncState>
      </div>
    </main>
  );
}

export default Blog;

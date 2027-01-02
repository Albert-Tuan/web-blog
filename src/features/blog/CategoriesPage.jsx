import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { categoriesApi } from '../../api/posts';
import { apiError } from '../../api/client';
import { useUrlQuery } from '../../hooks/useUrlQuery';
import { AsyncState, ListToolbar, Pagination } from '../../shared';

const ALLOWED = ['search', 'hasPosts', 'sortBy', 'sortOrder', 'page', 'pageSize'];
const FILTERS = [
  {
    key: 'hasPosts',
    label: 'Bài viết',
    options: [
      { value: 'true', label: 'Có bài công khai' },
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

export default function CategoriesPage() {
  const { query, page, onChange, onPage, requestKey } = useUrlQuery(ALLOWED, 'name|asc');
  const [data, setData] = useState(null);
  const [error, setError] = useState('');
  const [epoch, setEpoch] = useState(0);

  useEffect(() => {
    const controller = new AbortController();
    categoriesApi.list(JSON.parse(requestKey), controller.signal)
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

  return (
    <main className="main-content dd-blog-page">
      <div className="container">
        <section className="page-header">
          <h1>📚 Danh mục bài viết</h1>
          <p className="subtitle">Chọn chủ đề để xem danh sách bài viết công khai tương ứng</p>
        </section>

        <ListToolbar query={query} onChange={onChange} filters={FILTERS} sorts={SORTS} />

        <AsyncState
          loading={!data && !error}
          error={error}
          empty={data?.totalItems === 0}
          onRetry={() => { setError(''); setEpoch(v => v + 1); }}
        >
          <div className="dd-cat-grid">
            {data?.items.map(cat => (
              <Link key={cat.id} to={`/blog?categoryId=${cat.id}`} className="dd-cat-card">
                <h3>{cat.name}</h3>
                {cat.description && <p>{cat.description}</p>}
                <p className="post-meta">{cat.postCount} bài viết công khai</p>
              </Link>
            ))}
          </div>
          <Pagination
            page={page}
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

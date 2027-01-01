import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { getTags } from '../api/posts';
import { apiError } from '../api/client';
import { useUrlQuery } from '../hooks/useUrlQuery';
import { AsyncState, ListToolbar, Pagination } from '../shared';

const ALLOWED = ['search', 'minCount', 'sortBy', 'sortOrder', 'page', 'pageSize'];
const FILTERS = [
  {
    key: 'minCount',
    label: 'Số bài tối thiểu',
    options: [
      { value: '1', label: 'Từ 1 bài trở lên' },
      { value: '2', label: 'Từ 2 bài trở lên' },
      { value: '5', label: 'Từ 5 bài trở lên' },
    ],
  },
];
const SORTS = [
  { value: 'count|desc', label: 'Phổ biến nhất' },
  { value: 'count|asc', label: 'Ít bài nhất' },
  { value: 'name|asc', label: 'Tên A–Z' },
  { value: 'name|desc', label: 'Tên Z–A' },
];

function Tags() {
  const { query, onChange, onPage, requestKey } = useUrlQuery(ALLOWED, 'count|desc');
  const [data, setData] = useState(null);
  const [error, setError] = useState('');
  const [epoch, setEpoch] = useState(0);

  useEffect(() => {
    const controller = new AbortController();
    getTags(JSON.parse(requestKey), controller.signal)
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
          <h1>🏷️ Thẻ chủ đề (Tags)</h1>
          <p className="subtitle">Chủ đề và số bài viết công khai thực tế trong cơ sở dữ liệu</p>
        </section>

        <ListToolbar query={query} onChange={onChange} filters={FILTERS} sorts={SORTS} />

        <AsyncState
          loading={!data && !error}
          error={error}
          empty={data?.totalItems === 0}
          onRetry={() => { setError(''); setEpoch(v => v + 1); }}
        >
          <div className="tags-cloud mb-xl fade-in">
            {data?.items.map(tag => (
              <Link key={tag.name} to={`/blog?tag=${encodeURIComponent(tag.name)}`} className="tag-item">
                {tag.name} <span className="count">({tag.count})</span>
              </Link>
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

export default Tags;

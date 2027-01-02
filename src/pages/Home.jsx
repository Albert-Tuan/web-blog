import { useCallback } from 'react';
import { Link } from 'react-router-dom';
import { postsApi, tagsApi } from '../api/posts';
import { useApi } from '../hooks/useApi';
import PostCard from '../components/PostCard';
import { AsyncState } from '../shared';

const FEATURES = [
  ['Viết nhật ký', 'Lưu nháp, gắn danh mục và thẻ cho từng bài.'],
  ['Tìm bài', 'Tìm theo từ khóa, lọc theo danh mục và thẻ.'],
  ['Trao đổi', 'Bình luận ngay dưới bài viết.'],
  ['Bài chuyên sâu', 'Mở toàn văn với gói Premium.'],
];

function Home() {
  const loadLatest = useCallback(
    signal => postsApi.list({ page: 1, pageSize: 3, sortBy: 'publishedAt', sortOrder: 'desc' }, signal),
    [],
  );
  const loadTags = useCallback(signal => tagsApi.list({ page: 1, pageSize: 5 }, signal), []);
  const state = useApi(loadLatest);
  const topics = useApi(loadTags);
  const posts = state.data?.items || [];
  const tags = topics.data?.items || [];

  return (
    <main className="main-content dd-blog-page">
      <div className="container">
        <section className="home-hero">
          <div>
            <p className="home-eyebrow">Nhật ký học lập trình</p>
            <h1>Hành trình học code, được ghi lại rõ ràng.</h1>
            <p>
              Hôm nay học gì, vướng ở đâu, gỡ ra sao. Viết lại để mai mình còn nhớ,
              và để người đang kẹt đúng chỗ đó tìm thấy.
            </p>
            <div className="dd-hero-actions">
              <Link to="/blog" className="dd-btn dd-btn-primary">Đọc bài viết</Link>
              <Link to="/blog/new" className="dd-btn dd-btn-ghost">Viết nhật ký</Link>
            </div>
          </div>
          {/* Hình minh họa, không phải nội dung bài viết. */}
          <div className="home-code" aria-hidden="true">
            <figure>
              <figcaption>nhat-ky.js</figcaption>
              <pre>
                <span className="code-note">{'// Lỗi: danh sách tải đi tải lại mãi'}</span>
                {'\nuseEffect(() => {\n  loadPosts();\n}, [loadPosts]);\n\n'}
                <span className="code-note">{'// Gỡ: giữ nguyên hàm giữa các lần vẽ'}</span>
                {'\nconst loadPosts = useCallback(\n  () => api.get("/posts"),\n  [],\n);'}
              </pre>
            </figure>
            <p className="home-sticky">Ghi nhớ: hàm tạo mới mỗi lần vẽ thì effect cũng chạy lại.</p>
          </div>
        </section>

        <section className="home-section">
          <div className="dd-panel-head">
            <h2>Bài viết mới nhất</h2>
            <Link to="/blog" className="read-more">Xem tất cả bài viết</Link>
          </div>
          <AsyncState loading={state.loading} error={state.error} empty={posts.length === 0} onRetry={state.retry}>
            <div className="blog-grid">
              {posts.map(post => <PostCard key={post.id} post={post} />)}
            </div>
          </AsyncState>
        </section>

        <section className="home-section home-two">
          <div className="home-panel">
            <h2>Khám phá theo chủ đề</h2>
            <AsyncState loading={topics.loading} error={topics.error} empty={tags.length === 0} onRetry={topics.retry}>
              <ul>
                {tags.map(tag => (
                  <li key={tag.name}>
                    <Link to={`/blog?tag=${encodeURIComponent(tag.name)}`}>{tag.name}<span className="home-count">{tag.count} bài</span></Link>
                  </li>
                ))}
              </ul>
            </AsyncState>
          </div>
          <div className="home-panel home-premium">
            <h2>Nội dung chuyên sâu cho thành viên Premium</h2>
            <p>Mở toàn văn các bài phân tích kỹ, có ví dụ và cách làm từng bước.</p>
            <Link to="/premium" className="dd-btn">Tìm hiểu Premium</Link>
          </div>
        </section>

        <section className="home-section home-features" aria-label="Tính năng của DevDiary">
          {FEATURES.map(([title, text]) => (
            <div key={title}>
              <h3>{title}</h3>
              <p>{text}</p>
            </div>
          ))}
        </section>
      </div>
    </main>
  );
}

export default Home;

import { useCallback, useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { categoriesApi, postsApi } from '../api/posts';
import { servicesApi } from '../features/services/api';
import { formatVnd } from '../features/services/format';
import { useApi } from '../hooks/useApi';
import PostCard from '../components/PostCard';
import { AsyncState } from '../shared';

function Home() {
  const loadLatest = useCallback(
    signal => postsApi.list({ page: 1, pageSize: 3, sortBy: 'publishedAt', sortOrder: 'desc' }, signal),
    [],
  );
  const state = useApi(loadLatest);
  const posts = state.data?.items || [];

  const [topics, setTopics] = useState([]);
  const [plan, setPlan] = useState(null);

  useEffect(() => {
    const controller = new AbortController();
    categoriesApi.list(
      { page: 1, pageSize: 8, sortBy: 'postCount', sortOrder: 'desc' },
      controller.signal,
    ).then(result => { if (!controller.signal.aborted) setTopics(result.items || []); }).catch(() => {});
    return () => controller.abort();
  }, []);

  useEffect(() => {
    const controller = new AbortController();
    servicesApi.plan({ signal: controller.signal })
      .then(data => { if (!controller.signal.aborted) setPlan(data); })
      .catch(() => {});
    return () => controller.abort();
  }, []);

  return (
    <main className="main-content dd-blog-page">
      <div className="container">
        <section className="hero fade-in" aria-label="Giới thiệu DevDiary">
          <div>
            <p className="hero-eyebrow">Nhật ký lập trình · Học qua trải nghiệm thật</p>
            <h1>Ghi lại hành trình học lập trình cùng <em>DevDiary</em></h1>
            <p>
              DevDiary là không gian cùng nhau ghi lại nhật ký tự học lập trình, tìm kiếm bài viết theo chủ đề,
              trao đổi qua bình luận và khám phá các bài chuyên sâu dành cho thành viên.
            </p>
            <div className="dd-hero-actions">
              <Link to="/blog" className="dd-btn dd-btn-primary">Đọc bài viết</Link>
              <Link to="/blog/new" className="dd-btn dd-btn-ghost">Viết nhật ký</Link>
            </div>
          </div>
          <div className="hero-notebook" aria-hidden="true">
            <div className="hero-notebook-lines">
              <span></span><span></span><span></span><span></span><span></span>
            </div>
            <div className="hero-notebook-code">
              <span className="tok-k">const</span> baiHoc = <span className="tok-s">&quot;SQL join thực tế&quot;</span>;<br />
              baiHoc.ketLuan(<span className="tok-s">&quot;viết nhật ký mỗi ngày&quot;</span>);
            </div>
          </div>
        </section>

        <section className="mb-xl" aria-label="Tính năng nổi bật của DevDiary">
          <div className="dd-service-grid">
            <article className="dd-service-card">
              <h3>Viết nhật ký học tập</h3>
              <p>Ghi chú tiến độ hằng ngày, lưu nháp, gắn danh mục và thẻ chủ đề rõ ràng.</p>
            </article>
            <article className="dd-service-card">
              <h3>Tìm bài &amp; phân loại</h3>
              <p>Tra cứu nhanh theo tiêu đề, tóm tắt, nội dung bài viết, danh mục và tag tiếng Việt.</p>
            </article>
            <article className="dd-service-card">
              <h3>Bình luận &amp; trao đổi</h3>
              <p>Thảo luận trực tiếp dưới từng bài viết, lọc theo tác giả hoặc thời gian.</p>
            </article>
            <article className="dd-service-card">
              <h3>Nội dung chuyên sâu</h3>
              <p>Mở khóa toàn văn các bài kỹ thuật chuyên sâu với gói thành viên <Link to="/premium">Premium</Link>.</p>
            </article>
          </div>
        </section>

        {topics.length > 0 && (
          <section className="dd-topics" aria-label="Khám phá chủ đề">
            <div className="dd-panel-head">
              <h2>Khám phá chủ đề</h2>
            </div>
            <div className="dd-topics-grid">
              {topics.map(topic => (
                <Link key={topic.id} to={`/blog?categoryId=${topic.id}`} className="dd-topic-chip">
                  {topic.name}
                  <span className="count">{topic.postCount} bài</span>
                </Link>
              ))}
            </div>
          </section>
        )}

        <section className="mb-xl">
          <div className="dd-panel-head">
            <h2>Bài viết mới nhất</h2>
            <Link to="/blog" className="read-more">Xem tất cả bài viết</Link>
          </div>
          <AsyncState loading={state.loading} error={state.error} empty={posts.length === 0} onRetry={state.retry}>
            <div className="blog-grid">
              {posts.map(post => (
                <PostCard key={post.id} post={post} />
              ))}
            </div>
          </AsyncState>
        </section>

        <section className="dd-premium-banner" aria-label="Gói Premium">
          <div>
            <h2>Đọc trọn vẹn bài viết chuyên sâu</h2>
            <p>
              {plan && plan.isActive
                ? `Gói ${plan.name} — ${formatVnd(plan.priceVnd)} cho ${plan.durationDays} ngày đọc toàn văn Premium và tham gia bình luận.`
                : 'Mở khóa toàn văn các bài kỹ thuật chuyên sâu, không tự gia hạn, thanh toán một lần qua VNPAY.'}
            </p>
          </div>
          <Link to="/premium" className="dd-btn">Tìm hiểu Premium</Link>
        </section>

        <section className="about-content text-center fade-in">
          <h2>Về DevDiary</h2>
          <p>
            Chúng mình xây dựng DevDiary với mong muốn tạo một góc nhỏ bền bỉ cho hành trình học code:
            chia sẻ bài học thực tế, lỗi thường gặp và kinh nghiệm triển khai dự án.
          </p>
          <p>
            <strong>Tìm hiểu thêm:</strong>{' '}
            <Link to="/about">Đội ngũ thực hiện</Link>
            {' • '}
            <Link to="/contact">Liên hệ với chúng mình</Link>
          </p>
        </section>
      </div>
    </main>
  );
}

export default Home;

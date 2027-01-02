import { formatPostDate, formatPublicAuthor } from '../api/posts';
import { Link } from 'react-router-dom';

function PostCard({ post }) {
  return (
    <article className="post-card fade-in">
      {post.thumbnailUrl && (
        <div className="dd-card-thumb-wrap">
          <img src={post.thumbnailUrl} alt={post.title} className="dd-card-thumb" loading="lazy" />
        </div>
      )}
      <div className="post-card-header">
        <div className="dd-card-badges">
          {post.categoryName && (
            <Link to={`/blog?categoryId=${post.categoryId}`} className="dd-cat-pill">
              {post.categoryName}
            </Link>
          )}
          {post.isPremium && <span className="dd-badge dd-badge-premium">Premium</span>}
          {post.status && post.status !== 'Published' && <span className="dd-badge dd-badge-muted">{post.status}</span>}
        </div>
        <h3>{post.title}</h3>
        <p className="post-meta">
          <span>📅</span> {formatPostDate(post.publishedAt)}
          <span className="separator">•</span>
          <span>👤</span> {formatPublicAuthor(post.author, post.authorId)}
        </p>
      </div>

      <p className="post-excerpt">{post.excerpt}</p>

      <div className="post-tags">
        {(post.tags || []).map((tag, index) => (
          <Link key={`${tag}-${index}`} to={`/blog?tag=${encodeURIComponent(tag)}`} className="tag">
            {tag}
          </Link>
        ))}
      </div>

      <Link to={`/blog/${post.id}`} className="read-more">
        {post.isPremium ? 'Xem tóm tắt / Đọc bài' : 'Đọc tiếp'}
      </Link>
    </article>
  );
}

export default PostCard;

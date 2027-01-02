import { formatPostDate, formatPublicAuthor } from '../api/posts';
import { Link } from 'react-router-dom';

function CardFallback() {
  return (
    <div className="dd-card-fallback" aria-hidden="true">
      <svg viewBox="0 0 72 72">
        <rect x="10" y="6" width="52" height="60" rx="5" fill="#FFFFFF" stroke="#245443" strokeWidth="2.4"/>
        <line x1="20" y1="6" x2="20" y2="66" stroke="#C58B3A" strokeWidth="2"/>
        <line x1="27" y1="20" x2="54" y2="20" stroke="#245443" strokeWidth="2.6" strokeLinecap="round"/>
        <line x1="27" y1="30" x2="48" y2="30" stroke="#53655D" strokeWidth="2.6" strokeLinecap="round"/>
        <line x1="27" y1="40" x2="52" y2="40" stroke="#53655D" strokeWidth="2.6" strokeLinecap="round"/>
        <polyline points="30,52 36,58 50,46" fill="none" stroke="#C58B3A" strokeWidth="2.8" strokeLinecap="round" strokeLinejoin="round"/>
      </svg>
    </div>
  );
}

function PostCard({ post }) {
  const tags = post.tags || [];
  return (
    <article className="post-card fade-in">
      <div className="dd-card-thumb-wrap">
        {post.thumbnailUrl ? (
          <img src={post.thumbnailUrl} alt={post.title} className="dd-card-thumb" loading="lazy" />
        ) : (
          <CardFallback />
        )}
      </div>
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
          <span>{formatPostDate(post.publishedAt)}</span>
          <span className="separator" aria-hidden="true">•</span>
          <span>{formatPublicAuthor(post.author, post.authorId)}</span>
        </p>
      </div>

      <p className="post-excerpt">{post.excerpt}</p>

      {tags.length > 0 && (
        <div className="post-tags">
          {tags.map((tag, index) => (
            <Link key={`${tag}-${index}`} to={`/blog?tag=${encodeURIComponent(tag)}`} className="tag">
              {tag}
            </Link>
          ))}
        </div>
      )}

      <Link to={`/blog/${post.id}`} className="read-more">
        {post.isPremium ? 'Xem tóm tắt / Đọc bài' : 'Đọc tiếp'}
      </Link>
    </article>
  );
}

export default PostCard;

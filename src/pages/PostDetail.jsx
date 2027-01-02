import { useEffect, useRef, useState } from 'react';
import { useParams, Link, useNavigate } from 'react-router-dom';
import DOMPurify from 'dompurify';
import Prism from 'prismjs';
import 'prismjs/themes/prism.css';
import 'prismjs/components/prism-clike';
import 'prismjs/components/prism-csharp';
import 'prismjs/components/prism-javascript';
import 'prismjs/components/prism-typescript';
import 'prismjs/components/prism-jsx';
import 'prismjs/components/prism-css';
import 'prismjs/components/prism-sql';
import 'prismjs/components/prism-python';
import 'prismjs/components/prism-bash';
import 'prismjs/components/prism-json';
import { postsApi, formatPostDate, formatPublicAuthor } from '../api/posts';
import { apiError } from '../api/client';
import { useAuth } from '../auth/AuthContext';
import { ConfirmDialog } from '../shared';
import PostComments from '../features/blog/PostComments';

function PostDetail() {
  const { id } = useParams();
  const navigate = useNavigate();
  const contentRef = useRef(null);

  const [epoch, setEpoch] = useState(0);
  // Đổi người đăng nhập thì tải lại: quyền sửa/xóa và nội dung Premium phụ thuộc người xem.
  const { user } = useAuth();
  const requestKey = `${id}:${user?.id ?? 'guest'}:${epoch}`;
  const [result, setResult] = useState({ key: null, post: null, errorInfo: null });

  const [confirmDelete, setConfirmDelete] = useState(false);
  const [deleting, setDeleting] = useState(false);
  const [deleteError, setDeleteError] = useState('');

  useEffect(() => {
    const controller = new AbortController();
    postsApi.get(id, controller.signal)
      .then(data => {
        if (!controller.signal.aborted) setResult({ key: requestKey, post: data, errorInfo: null });
      })
      .catch(error => {
        if (!controller.signal.aborted) {
          setResult({
            key: requestKey,
            post: null,
            errorInfo: { status: error.response?.status ?? 0, message: apiError(error) },
          });
        }
      });
    return () => controller.abort();
  }, [id, requestKey]);

  const loading = result.key !== requestKey;
  const post = loading ? null : result.post;
  const errorInfo = loading ? null : result.errorInfo;

  useEffect(() => {
    if (post?.canReadFull && contentRef.current) {
      Prism.highlightAllUnder(contentRef.current);
    }
  }, [post]);

  async function remove() {
    if (!post || deleting) return;
    setDeleting(true);
    setDeleteError('');
    try {
      await postsApi.remove(id, post.version);
      navigate('/blog');
    } catch (error) {
      setDeleteError(apiError(error));
      setDeleting(false);
    }
  }

  if (loading) {
    return (
      <main className="main-content">
        <div className="container">
          <p role="status" className="dd-state">Đang tải bài viết…</p>
        </div>
      </main>
    );
  }

  if (errorInfo) {
    return (
      <main className="main-content">
        <div className="container">
          <div role="alert" className="dd-state dd-state-error">
            <h1>
              {errorInfo.status === 404
                ? 'Không tìm thấy bài viết'
                : errorInfo.status === 503
                  ? 'Tạm thời không xác minh được quyền đọc'
                  : 'Không tải được bài viết'}
            </h1>
            <p>{errorInfo.message}</p>
            <div className="post-actions" style={{ justifyContent: 'center' }}>
              {errorInfo.status !== 404 && (
                <button type="button" className="dd-btn" onClick={() => setEpoch(v => v + 1)}>Thử lại</button>
              )}
              <Link to="/blog" className="dd-btn dd-btn-ghost">← Quay lại danh sách bài viết</Link>
            </div>
          </div>
        </div>
      </main>
    );
  }

  if (!post) {
    return (
      <main className="main-content">
        <div className="container">
          <p role="status" className="dd-state">Không có dữ liệu bài viết.</p>
          <Link to="/blog">← Quay lại danh sách bài viết</Link>
        </div>
      </main>
    );
  }

  const sanitizedHtml = post.canReadFull && post.content
    ? DOMPurify.sanitize(post.content, { USE_PROFILES: { html: true } })
    : '';

  return (
    <main className="main-content dd-blog-page">
      <div className="container">
        <article className="post-detail fade-in">
          <Link to="/blog" className="back-link">
            ← Quay lại danh sách bài viết
          </Link>

          {(post.canEdit || post.canDelete) && (
            <div className="post-actions">
              {post.canEdit && <Link to={`/blog/${id}/edit`} className="dd-btn dd-btn-ghost">Sửa bài viết</Link>}
              {post.canDelete && (
                <button type="button" className="dd-btn dd-btn-danger" disabled={deleting} onClick={() => setConfirmDelete(true)}>
                  {deleting ? 'Đang xóa…' : 'Xóa bài viết'}
                </button>
              )}
            </div>
          )}

          {deleteError && <p role="alert" className="api-error">{deleteError}</p>}

          <div className="post-detail-header">
            <div className="dd-card-badges">
              {post.categoryName && (
                <Link to={`/blog?categoryId=${post.categoryId}`} className="dd-cat-pill">{post.categoryName}</Link>
              )}
              {post.isPremium && <span className="dd-badge dd-badge-premium">Premium</span>}
            </div>

            <h1>{post.title}</h1>

            <p className="post-meta">
              <span>📅</span> {formatPostDate(post.publishedAt)}
              <span className="separator">•</span>
              <span>👤</span> {formatPublicAuthor(post.author, post.authorId)}
            </p>

            <div className="post-tags">
              {(post.tags || []).map((tag, index) => (
                <Link key={`${tag}-${index}`} to={`/blog?tag=${encodeURIComponent(tag)}`} className="tag">
                  {tag}
                </Link>
              ))}
            </div>
          </div>

          {post.thumbnailUrl && (
            <img src={post.thumbnailUrl} alt={post.title} className="dd-detail-thumb" />
          )}

          {post.canReadFull ? (
            <div ref={contentRef} className="post-content" dangerouslySetInnerHTML={{ __html: sanitizedHtml }} />
          ) : (
            <section className="dd-premium-gate" aria-label="Bài viết chuyên sâu">
              <p className="post-excerpt">{post.excerpt}</p>
              <h2>🔒 Nội dung dành cho thành viên Premium</h2>
              <p>Bạn đang xem phần tóm tắt công khai. Hãy kích hoạt gói Premium để đọc toàn văn và tham gia bình luận.</p>
              <Link to="/premium" className="dd-btn dd-btn-primary">Nâng cấp gói Premium</Link>
            </section>
          )}

          <hr style={{ margin: '2rem 0', border: 'none', borderTop: '1px dashed var(--outline-variant)' }} />

          {post.canReadFull ? (
            <PostComments postId={post.id} />
          ) : (
            <p className="auth-hint">Bình luận chỉ mở cho độc giả có quyền đọc toàn văn bài viết này.</p>
          )}

          <ConfirmDialog
            open={confirmDelete}
            title={`Xóa bài viết “${post.title}”?`}
            message="Bài viết sẽ bị xóa mềm; mọi đường dẫn công khai và bình luận con sẽ không còn hiển thị."
            busy={deleting}
            onCancel={() => setConfirmDelete(false)}
            onConfirm={remove}
          />
        </article>
      </div>
    </main>
  );
}

export default PostDetail;

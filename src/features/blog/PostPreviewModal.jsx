import { useEffect, useRef } from 'react';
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
import { formatPostDate } from '../../api/posts';

export default function PostPreviewModal({ post, onClose }) {
  const contentRef = useRef(null);

  useEffect(() => {
    if (post && contentRef.current) Prism.highlightAllUnder(contentRef.current);
  }, [post]);

  useEffect(() => {
    if (!post) return;
    const onKey = event => {
      if (event.key === 'Escape') onClose?.();
    };
    document.addEventListener('keydown', onKey);
    return () => document.removeEventListener('keydown', onKey);
  }, [post, onClose]);

  if (!post) return null;

  const cleanHtml = DOMPurify.sanitize(post.content || '', { USE_PROFILES: { html: true } });

  return (
    <div
      className="dd-dialog-backdrop"
      role="presentation"
      onClick={event => { if (event.target === event.currentTarget) onClose?.(); }}
    >
      <div
        className="dd-dialog"
        role="dialog"
        aria-modal="true"
        aria-label={`Xem trước ${post.title}`}
        style={{ maxWidth: 820, maxHeight: '88vh', overflowY: 'auto' }}
      >
        <div className="dd-panel-head">
          <h2>{post.title}</h2>
          <button type="button" className="dd-btn dd-btn-ghost" onClick={onClose}>Đóng</button>
        </div>
        <p className="post-meta">
          <span>Trạng thái: <strong>{post.status}</strong></span>
          {' · '}
          <span>Danh mục: {post.categoryName}</span>
          {' · '}
          <span>{post.isPremium ? 'Premium' : 'Miễn phí'}</span>
          {' · '}
          <span>{formatPostDate(post.publishedAt)}</span>
        </p>
        {post.thumbnailUrl && <img src={post.thumbnailUrl} alt={post.title} className="dd-detail-thumb" />}
        <p><em>{post.excerpt}</em></p>
        <div ref={contentRef} className="post-content" dangerouslySetInnerHTML={{ __html: cleanHtml }} />
      </div>
    </div>
  );
}

import { useEffect, useRef, useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { mediaApi, postsApi } from '../api/posts';
import { apiError } from '../api/client';
import { useAuth } from '../auth/AuthContext';
import CategoryPicker from '../features/blog/CategoryPicker';
import RichTextEditor from '../features/blog/RichTextEditor';

function emptyForm() {
  return {
    title: '',
    excerpt: '',
    content: '',
    categoryId: 1,
    categoryName: 'Chưa phân loại',
    tagsText: '',
    thumbnailUrl: '',
    status: 'Draft',
    wantPremium: false,
    version: null,
  };
}

function toForm(post) {
  return {
    title: post.title ?? '',
    excerpt: post.excerpt ?? '',
    content: post.content ?? '',
    categoryId: post.categoryId ?? 1,
    categoryName: post.categoryName ?? 'Chưa phân loại',
    tagsText: (post.tags || []).join(', '),
    thumbnailUrl: post.thumbnailUrl ?? '',
    status: post.status ?? 'Draft',
    wantPremium: Boolean(post.isPremium),
    version: post.version ?? 1,
  };
}

function EditorForm({ id, isAdmin, loadedPost, onReload }) {
  const navigate = useNavigate();
  const thumbInputRef = useRef(null);

  const [form, setForm] = useState(() => (loadedPost ? toForm(loadedPost) : emptyForm()));
  const [dirty, setDirty] = useState(false);
  const [saving, setSaving] = useState(false);
  const [uploadingThumb, setUploadingThumb] = useState(false);
  const [error, setError] = useState('');
  const [fieldErrors, setFieldErrors] = useState({});
  const [conflictDraftCopy, setConflictDraftCopy] = useState(null);

  useEffect(() => {
    if (!dirty) return;
    const onBeforeUnload = event => {
      event.preventDefault();
      event.returnValue = '';
    };
    window.addEventListener('beforeunload', onBeforeUnload);
    return () => window.removeEventListener('beforeunload', onBeforeUnload);
  }, [dirty]);

  function updateField(name, value) {
    setForm(prev => ({ ...prev, [name]: value }));
    setDirty(true);
  }

  async function handleThumbnailUpload(event) {
    const file = event.target.files?.[0];
    event.target.value = '';
    if (!file) return;
    setUploadingThumb(true);
    setError('');
    try {
      const uploaded = await mediaApi.uploadImage(file);
      updateField('thumbnailUrl', uploaded.url);
    } catch (err) {
      setError(apiError(err));
    } finally {
      setUploadingThumb(false);
    }
  }

  function buildPayload(statusOverride) {
    const tags = form.tagsText
      .split(',')
      .map(t => t.trim())
      .filter(Boolean);

    return {
      title: form.title.trim(),
      excerpt: form.excerpt.trim(),
      content: form.content,
      categoryId: Number(form.categoryId) || 1,
      tags,
      thumbnailUrl: form.thumbnailUrl.trim() || null,
      status: statusOverride ?? form.status,
      version: form.version,
    };
  }

  async function submit(event) {
    event.preventDefault();
    if (saving) return;
    setSaving(true);
    setError('');
    setFieldErrors({});
    setConflictDraftCopy(null);

    try {
      if (!id) {
        if (isAdmin && form.wantPremium) {
          const draft = await postsApi.create(buildPayload('Draft'));
          let current = draft;
          try {
            current = await postsApi.adminSetPremium(draft.id, { isPremium: true, version: draft.version });
          } catch (premErr) {
            setDirty(false);
            setError(`Đã lưu bản nháp #${draft.id}, nhưng bật Premium thất bại: ${apiError(premErr)}. Hãy thử bật lại ở bước sửa bài.`);
            navigate(`/blog/${draft.id}/edit`, { replace: true });
            return;
          }

          if (form.status === 'Published') {
            current = await postsApi.adminUpdate(current.id, {
              ...buildPayload('Published'),
              version: current.version,
            });
          }
          setDirty(false);
          navigate(current.status === 'Published' ? `/blog/${current.id}` : '/admin/posts');
          return;
        }

        const created = await postsApi.create(buildPayload());
        setDirty(false);
        navigate(created.status === 'Published' ? `/blog/${created.id}` : '/account/posts');
        return;
      }

      const payload = buildPayload(loadedPost?.status === 'Hidden' ? 'Hidden' : form.status);
      const saved = isAdmin
        ? await postsApi.adminUpdate(id, payload)
        : await postsApi.update(id, payload);
      setDirty(false);
      navigate(saved.status === 'Published' ? `/blog/${saved.id}` : isAdmin ? '/admin/posts' : '/account/posts');
    } catch (err) {
      const serverErrors = err.response?.data?.errors;
      if (serverErrors) setFieldErrors(serverErrors);

      if (err.response?.status === 409) {
        setConflictDraftCopy({
          title: form.title,
          excerpt: form.excerpt,
          content: form.content,
          tagsText: form.tagsText,
        });
      }
      setError(apiError(err));
      setSaving(false);
    }
  }

  return (
    <>
      {dirty && (
        <p role="status" className="dd-unsaved-banner">
          ⚠️ Bạn có thay đổi chưa lưu. Nhớ nhấn lưu trước khi rời khỏi trang.
        </p>
      )}
      <form className="post-editor" onSubmit={submit}>
        <fieldset disabled={saving}>
          <label htmlFor="title">Tiêu đề (1–200 ký tự)</label>
          <input
            id="title"
            name="title"
            required
            maxLength={200}
            value={form.title}
            onChange={e => updateField('title', e.target.value)}
          />
          {fieldErrors.title && <p role="alert" className="dd-field-error">{fieldErrors.title.join(' ')}</p>}

          <label htmlFor="excerpt">Tóm tắt (1–500 ký tự)</label>
          <textarea
            id="excerpt"
            name="excerpt"
            required
            maxLength={500}
            rows={3}
            value={form.excerpt}
            onChange={e => updateField('excerpt', e.target.value)}
          />
          {fieldErrors.excerpt && <p role="alert" className="dd-field-error">{fieldErrors.excerpt.join(' ')}</p>}

          <label htmlFor="categoryId">Danh mục</label>
          <CategoryPicker
            value={form.categoryId}
            initialLabel={form.categoryName}
            disabled={saving}
            error={fieldErrors.categoryId?.join(' ')}
            onChange={catId => updateField('categoryId', catId)}
          />

          <label htmlFor="tags">Thẻ (phân cách bằng dấu phẩy; tối đa 10 thẻ, mỗi thẻ 1–40 ký tự)</label>
          <input
            id="tags"
            name="tags"
            value={form.tagsText}
            placeholder="VD: React, C#, SQLite"
            onChange={e => updateField('tagsText', e.target.value)}
          />
          {fieldErrors.tags && <p role="alert" className="dd-field-error">{fieldErrors.tags.join(' ')}</p>}

          <label htmlFor="thumbnailUrl">Ảnh minh họa (URL /api/media/images/... hoặc tải lên)</label>
          <div className="dd-picker-row">
            <input
              id="thumbnailUrl"
              name="thumbnailUrl"
              maxLength={500}
              value={form.thumbnailUrl}
              placeholder="/api/media/images/..."
              onChange={e => updateField('thumbnailUrl', e.target.value)}
              style={{ flex: 1 }}
            />
            <input
              ref={thumbInputRef}
              type="file"
              accept="image/jpeg,image/png,image/webp"
              aria-label="Tải ảnh minh họa"
              style={{ display: 'none' }}
              onChange={handleThumbnailUpload}
            />
            <button
              type="button"
              className="dd-btn dd-btn-ghost"
              disabled={saving || uploadingThumb}
              onClick={() => thumbInputRef.current?.click()}
            >
              {uploadingThumb ? 'Đang tải…' : 'Tải ảnh đại diện'}
            </button>
          </div>
          {fieldErrors.thumbnailUrl && <p role="alert" className="dd-field-error">{fieldErrors.thumbnailUrl.join(' ')}</p>}

          <label htmlFor="content">Nội dung bài viết</label>
          <RichTextEditor
            id="content"
            value={form.content}
            disabled={saving}
            error={fieldErrors.content?.join(' ')}
            onChange={html => updateField('content', html)}
          />

          <label htmlFor="status">Trạng thái bài viết</label>
          {loadedPost?.status === 'Hidden' ? (
            <p role="status" className="auth-hint">
              Bài viết đang ở trạng thái <strong>Hidden</strong> (lưu chỉnh sửa sẽ giữ nguyên trạng thái Hidden; dùng màn quản trị để hiện lại).
            </p>
          ) : (
            <select
              id="status"
              name="status"
              value={form.status}
              onChange={e => updateField('status', e.target.value)}
            >
              <option value="Draft">Bản nháp (Draft)</option>
              <option value="Published">Công khai (Published)</option>
            </select>
          )}

          {!id && isAdmin && (
            <label style={{ display: 'flex', alignItems: 'center', gap: '8px', marginTop: '1rem' }}>
              <input
                type="checkbox"
                checked={form.wantPremium}
                style={{ width: 'auto' }}
                onChange={e => updateField('wantPremium', e.target.checked)}
              />
              <span>Bài viết Premium (hệ thống sẽ tạo Draft → bật Premium → xuất bản an toàn)</span>
            </label>
          )}

          <div className="post-actions">
            <button type="submit" className="dd-btn dd-btn-primary">
              {saving ? 'Đang lưu…' : id ? 'Lưu thay đổi' : form.status === 'Published' ? 'Lưu & xuất bản' : 'Lưu bản nháp'}
            </button>
            {!saving && (
              <Link to={id ? `/blog/${id}` : isAdmin ? '/admin/posts' : '/blog'}>Hủy</Link>
            )}
          </div>
        </fieldset>

        {error && <p role="alert" className="api-error">{error}</p>}

        {conflictDraftCopy && (
          <div className="dd-conflict-box" role="region" aria-label="Xung đột phiên bản">
            <p><strong>Xung đột phiên bản (409):</strong> Bài viết vừa được sửa ở nơi khác. Bạn hãy sao chép nội dung bên dưới trước khi tải lại.</p>
            <button type="button" className="dd-btn" onClick={onReload}>
              Tải lại bài mới nhất
            </button>
            <div className="dd-conflict-copy">
              <p><strong>Tiêu đề đang soạn:</strong> {conflictDraftCopy.title}</p>
              <p><strong>Tóm tắt đang soạn:</strong> {conflictDraftCopy.excerpt}</p>
              <p><strong>Tags đang soạn:</strong> {conflictDraftCopy.tagsText}</p>
              <pre>{conflictDraftCopy.content}</pre>
            </div>
          </div>
        )}
      </form>
    </>
  );
}

export default function PostEditor() {
  const { id } = useParams();
  const { user } = useAuth();
  const isAdmin = user?.role === 'Admin';
  const [reloadEpoch, setReloadEpoch] = useState(0);
  const requestKey = id ? `${id}:${isAdmin}:${reloadEpoch}` : 'new';
  const [state, setState] = useState({ key: null, post: null, error: '' });

  useEffect(() => {
    if (!id) return;
    const controller = new AbortController();
    const loader = isAdmin ? postsApi.adminGet(id, controller.signal) : postsApi.getMine(id, controller.signal);
    loader
      .then(data => {
        if (!controller.signal.aborted) setState({ key: requestKey, post: data, error: '' });
      })
      .catch(err => {
        if (!controller.signal.aborted) setState({ key: requestKey, post: null, error: apiError(err) });
      });
    return () => controller.abort();
  }, [id, isAdmin, requestKey]);

  const loading = Boolean(id) && state.key !== requestKey;
  const loadedPost = loading ? null : state.post;
  const loadError = loading ? '' : state.error;
  const readOnlyForMember = Boolean(id && loadedPost && !isAdmin && !loadedPost.canEdit);

  return (
    <main className="main-content dd-blog-page">
      <div className="container">
        <h1>{id ? 'Sửa bài viết' : 'Tạo bài viết mới'}</h1>
        <p>Tác giả hiện tại: <strong>{user?.displayName || 'Thành viên'}</strong></p>

        {loading && <p role="status" className="dd-state">Đang tải bài viết…</p>}
        {loadError && (
          <div role="alert" className="dd-state dd-state-error">
            <p>{loadError}</p>
            <Link to={isAdmin ? '/admin/posts' : '/account/posts'}>← Quay lại danh sách</Link>
          </div>
        )}

        {!loading && !loadError && readOnlyForMember && (
          <div role="alert" className="dd-state dd-state-error">
            <p>Bài viết này đang ở trạng thái Premium hoặc bị ẩn nên chỉ Admin mới được chỉnh sửa.</p>
            <Link to="/account/posts">← Quay về Bài viết của tôi</Link>
          </div>
        )}

        {!loading && !loadError && !readOnlyForMember && (
          <EditorForm
            key={id ? `${id}:${loadedPost?.version ?? 0}:${reloadEpoch}` : 'new'}
            id={id}
            isAdmin={isAdmin}
            loadedPost={loadedPost}
            onReload={() => setReloadEpoch(v => v + 1)}
          />
        )}
      </div>
    </main>
  );
}

import { useEffect, useRef, useState } from 'react';
import { Editor } from '@tinymce/tinymce-react';
import { mediaApi } from '../../api/posts';
import { apiError } from '../../api/client';

/**
 * Trình soạn thảo TinyMCE (B4) với fallback textarea đồng bộ hai chiều:
 * - Không reset nội dung khi component cha rerender.
 * - Upload ảnh qua Axios client (có CSRF) giữ URL tương đối /api/media/images/...
 * - Nếu thiếu VITE_TINYMCE_API_KEY hoặc script TinyMCE không tải được, giữ nguyên HTML hiện có
 *   và cho phép soạn thảo bằng textarea kèm thông báo rõ.
 */
export default function RichTextEditor({ id = 'content', value, onChange, disabled = false, error }) {
  const editorRef = useRef(null);
  const fileInputRef = useRef(null);
  const tinymceApiKey = (import.meta.env.VITE_TINYMCE_API_KEY || '').trim();
  const hasApiKey = tinymceApiKey.length > 0;

  const [editorReady, setEditorReady] = useState(false);
  const [loadFailed, setLoadFailed] = useState(!hasApiKey);
  const [useFallback, setUseFallback] = useState(!hasApiKey);
  const [uploading, setUploading] = useState(false);
  const [uploadError, setUploadError] = useState('');

  useEffect(() => {
    if (!hasApiKey) return;
    const timer = setTimeout(() => {
      if (!editorRef.current) setLoadFailed(true);
    }, 3500);
    return () => clearTimeout(timer);
  }, [hasApiKey]);

  const showFallback = !hasApiKey || useFallback || (loadFailed && !editorReady);

  async function handleDirectImageUpload(event) {
    const file = event.target.files?.[0];
    event.target.value = '';
    if (!file) return;
    setUploading(true);
    setUploadError('');
    try {
      const uploaded = await mediaApi.uploadImage(file);
      const snippet = `<p><img src="${uploaded.url}" alt="${file.name.replace(/"/g, '&quot;')}" /></p>`;
      if (editorRef.current && !showFallback) {
        editorRef.current.insertContent(snippet);
      } else {
        onChange((value ? `${value}\n` : '') + snippet);
      }
    } catch (err) {
      setUploadError(apiError(err));
    } finally {
      setUploading(false);
    }
  }

  return (
    <div className="dd-editor-wrap">
      <div className="dd-editor-toolbar">
        <div>
          <input
            ref={fileInputRef}
            type="file"
            accept="image/jpeg,image/png,image/webp"
            aria-label="Tải ảnh lên bài viết"
            style={{ display: 'none' }}
            onChange={handleDirectImageUpload}
            disabled={disabled || uploading}
          />
          <button
            type="button"
            className="dd-btn dd-btn-ghost"
            disabled={disabled || uploading}
            onClick={() => fileInputRef.current?.click()}
          >
            {uploading ? 'Đang tải ảnh…' : '🖼️ Chèn ảnh (JPEG/PNG/WebP ≤ 3MB)'}
          </button>
        </div>
        {hasApiKey && editorReady && (
          <button
            type="button"
            className="dd-btn dd-btn-ghost"
            onClick={() => setUseFallback(v => !v)}
          >
            {showFallback ? 'Dùng trình soạn thảo TinyMCE' : 'Chuyển sang HTML thuần'}
          </button>
        )}
      </div>

      {uploadError && <p role="alert" className="api-error">{uploadError}</p>}

      {showFallback && (
        <p role="status" className="auth-hint">
          {!hasApiKey
            ? 'Chưa cấu hình VITE_TINYMCE_API_KEY nên dùng trình soạn thảo HTML dự phòng. Bạn vẫn đọc và soạn đầy đủ nội dung bên dưới.'
            : loadFailed && !editorReady
              ? 'Trình soạn thảo TinyMCE chưa tải được (offline hoặc bị chặn). Bạn vẫn xem và chỉnh sửa đầy đủ nội dung HTML bên dưới.'
              : 'Đang dùng chế độ soạn thảo HTML thuần.'}
        </p>
      )}

      {!showFallback && (
        <Editor
          apiKey={tinymceApiKey}
          disabled={disabled}
          value={value}
          onInit={(_evt, editor) => {
            editorRef.current = editor;
            setEditorReady(true);
            setLoadFailed(false);
          }}
          onLoadContent={() => setEditorReady(true)}
          onEditorChange={nextHtml => onChange(nextHtml)}
          init={{
            height: 360,
            menubar: false,
            plugins: ['lists', 'link', 'image', 'table', 'codesample', 'preview', 'fullscreen'],
            toolbar: 'undo redo | blocks | bold italic underline | bullist numlist | link image table codesample | preview fullscreen',
            block_formats: 'Đoạn văn=p; Tiêu đề 2=h2; Tiêu đề 3=h3; Tiêu đề 4=h4; Trích dẫn=blockquote',
            relative_urls: true,
            remove_script_host: true,
            convert_urls: false,
            automatic_uploads: true,
            images_upload_handler: async (blobInfo) => {
              const uploaded = await mediaApi.uploadImage(blobInfo.blob());
              return uploaded.url;
            },
          }}
        />
      )}

      {showFallback && (
        <textarea
          id={id}
          name={id}
          rows={14}
          maxLength={100000}
          disabled={disabled}
          value={value}
          onChange={event => onChange(event.target.value)}
        />
      )}

      {error && <p role="alert" className="dd-field-error">{error}</p>}
    </div>
  );
}

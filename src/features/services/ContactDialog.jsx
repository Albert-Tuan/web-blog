import { useEffect, useRef, useState } from 'react';
import { apiError } from '../../api/client';
import { AsyncState } from '../../shared';
import { servicesApi } from './api';
import { NEXT_STATUSES, STATUS_LABELS } from './contactStatus';

// Xem chi tiết một liên hệ và đổi trạng thái. onUpdated báo trang danh sách tải lại.
export default function ContactDialog({ id, onClose, onUpdated }) {
  const [contact, setContact] = useState(null);
  const [loadError, setLoadError] = useState('');
  const [saveError, setSaveError] = useState('');
  const [saving, setSaving] = useState(false);
  const [reload, setReload] = useState(0);
  const closeRef = useRef(null);

  useEffect(() => {
    const controller = new AbortController();
    servicesApi.contact(id, { signal: controller.signal })
      .then(result => { setContact(result); setLoadError(''); })
      .catch(error => { if (!controller.signal.aborted) setLoadError(apiError(error)); });
    return () => controller.abort();
  }, [id, reload]);

  // Mở hộp thoại thì đưa con trỏ vào nút Đóng, đóng thì trả về chỗ cũ.
  useEffect(() => {
    const previous = document.activeElement;
    closeRef.current?.focus();
    return () => previous?.focus?.();
  }, []);

  useEffect(() => {
    const handleKeyDown = event => { if (event.key === 'Escape' && !saving) onClose(); };
    document.addEventListener('keydown', handleKeyDown);
    return () => document.removeEventListener('keydown', handleKeyDown);
  }, [onClose, saving]);

  const handleStatus = async (status) => {
    setSaving(true);
    setSaveError('');
    try {
      setContact(await servicesApi.setContactStatus(contact.id, { status, version: contact.version }));
      onUpdated();
    } catch (error) {
      setSaveError(apiError(error));
      // 409: người khác đã sửa trước, tải lại để Admin thấy dữ liệu mới nhất.
      if (error.response?.status === 409) { setReload(value => value + 1); onUpdated(); }
    } finally {
      setSaving(false);
    }
  };

  return (
    <div className="dd-dialog-backdrop" role="presentation">
      <div className="dd-dialog" role="dialog" aria-modal="true" aria-labelledby="contact-dialog-title">
        <h2 id="contact-dialog-title">Liên hệ #{id}</h2>
        <AsyncState loading={!contact && !loadError} error={loadError}
          onRetry={() => { setLoadError(''); setReload(value => value + 1); }}>
          {contact && (
            <>
              <p><strong>Người gửi:</strong> {contact.name} ({contact.email})</p>
              <p><strong>Chủ đề:</strong> {contact.subject}</p>
              <p><strong>Trạng thái:</strong> <span className="dd-badge">{STATUS_LABELS[contact.status]}</span></p>
              <p><strong>Gửi lúc:</strong> {new Date(contact.createdAt).toLocaleString('vi-VN')}</p>
              <p style={{ whiteSpace: 'pre-wrap', overflowWrap: 'anywhere', maxHeight: '40vh', overflowY: 'auto' }}>{contact.message}</p>
            </>
          )}
        </AsyncState>
        {saveError && <p role="alert" className="api-error">{saveError}</p>}
        <div className="dd-dialog-actions">
          <button type="button" ref={closeRef} className="dd-btn dd-btn-ghost" disabled={saving} onClick={onClose}>Đóng</button>
          {contact && !loadError && NEXT_STATUSES[contact.status].map(status => (
            <button key={status} type="button" className="dd-btn" disabled={saving} onClick={() => handleStatus(status)}>
              Đánh dấu {STATUS_LABELS[status].toLowerCase()}
            </button>
          ))}
        </div>
      </div>
    </div>
  );
}

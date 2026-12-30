import { useEffect, useState } from 'react';
import { apiError } from '../../api/client';
import { AsyncState } from '../../shared';
import { servicesApi } from './api';
import { NEXT_STATUSES, STATUS_LABELS } from './contactStatus';
import Dialog from './Dialog';
import { formatDate } from './format';

// Xem chi tiết một liên hệ và đổi trạng thái. onUpdated báo trang danh sách tải lại.
export default function ContactDialog({ id, onClose, onUpdated }) {
  const [contact, setContact] = useState(null);
  const [loadError, setLoadError] = useState('');
  const [saveError, setSaveError] = useState('');
  const [saving, setSaving] = useState(false);
  const [reload, setReload] = useState(0);

  useEffect(() => {
    const controller = new AbortController();
    servicesApi.contact(id, { signal: controller.signal })
      .then(result => { setContact(result); setLoadError(''); })
      .catch(error => { if (!controller.signal.aborted) setLoadError(apiError(error)); });
    return () => controller.abort();
  }, [id, reload]);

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

  const actions = contact && !loadError && NEXT_STATUSES[contact.status].map(status => (
    <button key={status} type="button" className="dd-btn" disabled={saving} onClick={() => handleStatus(status)}>
      Đánh dấu {STATUS_LABELS[status].toLowerCase()}
    </button>
  ));

  return (
    <Dialog title={`Liên hệ #${id}`} busy={saving} onClose={onClose} actions={actions}>
      <AsyncState loading={!contact && !loadError} error={loadError}
        onRetry={() => { setLoadError(''); setReload(value => value + 1); }}>
        {contact && (
          <>
            <p><strong>Người gửi:</strong> {contact.name} ({contact.email})</p>
            <p><strong>Chủ đề:</strong> {contact.subject}</p>
            <p><strong>Trạng thái:</strong> <span className="dd-badge">{STATUS_LABELS[contact.status]}</span></p>
            <p><strong>Gửi lúc:</strong> {formatDate(contact.createdAt)}</p>
            <p style={{ whiteSpace: 'pre-wrap', overflowWrap: 'anywhere', maxHeight: '40vh', overflowY: 'auto' }}>{contact.message}</p>
          </>
        )}
      </AsyncState>
      {saveError && <p role="alert" className="api-error">{saveError}</p>}
    </Dialog>
  );
}

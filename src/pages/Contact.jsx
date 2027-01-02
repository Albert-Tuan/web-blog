import { useState } from 'react';
import { apiError } from '../api/client';
import { servicesApi } from '../features/services/api';
import FormField from '../features/services/FormField';

const EMPTY_FORM = { name: '', email: '', subject: '', message: '' };

// API trả lỗi dạng { Name: ['...'] }; đổi thành { name: '...' } để hiện dưới đúng ô.
function fieldErrors(error) {
  const errors = {};
  for (const [key, messages] of Object.entries(error.response?.data?.errors ?? {})) {
    const name = key.charAt(0).toLowerCase() + key.slice(1);
    if (name in EMPTY_FORM) errors[name] = messages.join(' ');
  }
  return errors;
}

function Contact() {
  const [formData, setFormData] = useState(EMPTY_FORM);
  const [errors, setErrors] = useState({});
  const [formError, setFormError] = useState('');
  const [sending, setSending] = useState(false);
  const [saved, setSaved] = useState(null);

  const handleChange = (event) => {
    const { name, value } = event.target;
    setFormData(prev => ({ ...prev, [name]: value }));
    setErrors(prev => ({ ...prev, [name]: '' }));
  };

  const handleSubmit = async (event) => {
    event.preventDefault();
    if (sending) return;
    setSending(true);
    setSaved(null);
    setErrors({});
    setFormError('');
    try {
      const result = await servicesApi.sendContact(formData);
      // Chỉ báo thành công và xóa form sau khi API xác nhận đã lưu.
      setSaved(result);
      setFormData(EMPTY_FORM);
    } catch (error) {
      const invalid = fieldErrors(error);
      setErrors(invalid);
      if (Object.keys(invalid).length === 0) setFormError(apiError(error));
    } finally {
      setSending(false);
    }
  };

  return (
    <main className="main-content">
      <div className="container">
        <section className="page-header">
          <h1>✉️ Liên hệ</h1>
          <p className="subtitle">Hãy liên hệ với chúng tôi nếu bạn có câu hỏi hoặc muốn trò chuyện!</p>
        </section>

        <div className="contact-form fade-in">
          <form onSubmit={handleSubmit}>
            <FormField label="Tên của bạn" name="name" value={formData.name} onChange={handleChange}
              error={errors.name} placeholder="Nhập tên của bạn..." minLength={2} maxLength={80} required />
            <FormField label="Email" name="email" type="email" value={formData.email} onChange={handleChange}
              error={errors.email} placeholder="email@example.com" maxLength={254} required />
            <FormField label="Chủ đề" name="subject" value={formData.subject} onChange={handleChange}
              error={errors.subject} placeholder="Chủ đề bạn muốn thảo luận..." minLength={3} maxLength={150} required />
            <FormField label="Nội dung" name="message" multiline value={formData.message} onChange={handleChange}
              error={errors.message} placeholder="Viết tin nhắn của bạn ở đây..." minLength={10} maxLength={3000} required />

            {saved && (
              <p className="auth-hint" role="status">
                Đã gửi liên hệ thành công. Mã liên hệ của bạn là <strong>#{saved.id}</strong>.
              </p>
            )}
            {formError && <p className="api-error" role="alert">{formError}</p>}
            <button type="submit" className="submit-btn" disabled={sending}>
              {sending ? 'Đang gửi…' : '📤 Gửi tin nhắn'}
            </button>
          </form>
        </div>

        {/* Alternative contact methods */}
        <div className="about-content text-center fade-in" style={{ marginTop: '2rem' }}>
          <h2>Hoặc liên hệ qua</h2>
          <p>
            📧 Email: <a href="mailto:albert.tuan@email.com">albert.tuan@email.com</a>
          </p>
          <p>
            💻 GitHub: <a href="https://github.com/Albert-Tuan" target="_blank" rel="noopener noreferrer">github.com/Albert-Tuan</a>
          </p>
        </div>
      </div>
    </main>
  );
}

export default Contact;

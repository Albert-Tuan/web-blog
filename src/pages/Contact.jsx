import { useState } from 'react';

// F0: API nhận liên hệ (POST /api/contacts) chưa có nên form chỉ giữ dữ liệu,
// không báo gửi thành công. S1 thay bằng lời gọi API thật và hiện mã liên hệ.
function Contact() {
  const [formData, setFormData] = useState({
    name: '',
    email: '',
    subject: '',
    message: ''
  });

  const handleChange = (e) => {
    const { name, value } = e.target;
    setFormData(prev => ({
      ...prev,
      [name]: value
    }));
  };

  const handleSubmit = (e) => {
    e.preventDefault();
  };

  return (
    <main className="main-content">
      <div className="container">
        <section className="page-header">
          <h1>✉️ Liên hệ</h1>
          <p className="subtitle">Hãy liên hệ với tôi nếu bạn có câu hỏi hoặc muốn trò chuyện!</p>
        </section>

        <div className="contact-form fade-in">
          <p className="auth-hint" role="status">
            Chức năng gửi liên hệ chưa được tích hợp. Vui lòng dùng email hoặc GitHub bên dưới.
          </p>
          <form onSubmit={handleSubmit}>
            <div className="form-group">
              <label htmlFor="name">Tên của bạn</label>
              <input
                type="text"
                id="name"
                name="name"
                value={formData.name}
                onChange={handleChange}
                placeholder="Nhập tên của bạn..."
                required
              />
            </div>

            <div className="form-group">
              <label htmlFor="email">Email</label>
              <input
                type="email"
                id="email"
                name="email"
                value={formData.email}
                onChange={handleChange}
                placeholder="email@example.com"
                required
              />
            </div>

            <div className="form-group">
              <label htmlFor="subject">Chủ đề</label>
              <input
                type="text"
                id="subject"
                name="subject"
                value={formData.subject}
                onChange={handleChange}
                placeholder="Chủ đề bạn muốn thảo luận..."
                required
              />
            </div>

            <div className="form-group">
              <label htmlFor="message">Nội dung</label>
              <textarea
                id="message"
                name="message"
                value={formData.message}
                onChange={handleChange}
                placeholder="Viết tin nhắn của bạn ở đây..."
                required
              />
            </div>

            <button type="submit" className="submit-btn" disabled>
              📤 Gửi tin nhắn (chưa tích hợp)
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

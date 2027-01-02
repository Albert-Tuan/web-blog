import { Link } from 'react-router-dom';

const MEMBERS = [
  {
    name: 'Đặng Tuấn Anh',
    role: 'Tài khoản và phân quyền',
    work: 'Đăng ký, đăng nhập, đăng nhập Google, hồ sơ, quản lý người dùng và vai trò.',
    goal: 'Tài khoản an toàn, ai có quyền gì thì chỉ làm được việc đó.',
    github: 'Albert-Tuan',
  },
  {
    name: 'Lê Quốc Nhi',
    role: 'Blog và nội dung',
    work: 'Bài viết, danh mục, thẻ, bình luận, ảnh, trình soạn bài và trang chủ.',
    goal: 'Viết bài dễ, tìm bài nhanh, đọc thoải mái trên mọi màn hình.',
    github: 'lequocnhi1702-dev',
  },
  {
    name: 'Phạm Tài Nguyên',
    role: 'Dịch vụ và vận hành',
    work: 'Premium, thanh toán VNPAY, liên hệ, thống kê quản trị, cơ sở dữ liệu và máy chủ.',
    goal: 'Thanh toán đúng, dữ liệu không mất, website chạy ổn định.',
    github: 'nguyendpham101-coder',
  },
];

function MemberCard({ name, role, work, goal, github }) {
  return (
    <article className="member-card">
      <h3>{name}</h3>
      <p className="member-role">{role}</p>
      <p><strong>Phụ trách:</strong> {work}</p>
      <p><strong>Mục tiêu:</strong> {goal}</p>
      <p>
        <a href={`https://github.com/${github}`} target="_blank" rel="noopener noreferrer">GitHub: {github}</a>
      </p>
    </article>
  );
}

function About() {
  return (
    <main className="main-content">
      <div className="container">
        <section className="page-header">
          <h1>📖 Về chúng tôi</h1>
          <p className="subtitle">Ba sinh viên cùng làm một nhật ký học lập trình</p>
        </section>

        <section className="member-list fade-in" aria-label="Thành viên nhóm">
          {MEMBERS.map(member => <MemberCard key={member.github} {...member} />)}
        </section>

        <div className="about-content fade-in">
          <h2>DevDiary là gì?</h2>
          <p>
            DevDiary là blog nhiều tác giả, đồ án môn Lập trình web của nhóm. Người đọc tìm bài theo chủ đề,
            người học ghi lại nhật ký và bình luận, gói Premium mở toàn văn các bài chuyên sâu.
          </p>

          <h2>Công nghệ sử dụng</h2>
          <ul>
            <li><strong>Giao diện:</strong> React, React Router, Vite</li>
            <li><strong>Máy chủ API:</strong> ASP.NET Core, Entity Framework Core</li>
            <li><strong>Cơ sở dữ liệu:</strong> SQLite</li>
            <li><strong>Vận hành:</strong> Docker, Caddy, Microsoft Azure</li>
          </ul>

          <h2>Mã nguồn và liên hệ</h2>
          <p>
            Mã nguồn nằm ở{' '}
            <a href="https://github.com/Albert-Tuan/web-blog" target="_blank" rel="noopener noreferrer">GitHub của dự án</a>.
            Có câu hỏi hay góp ý, hãy gửi qua trang <Link to="/contact">Liên hệ</Link>.
          </p>
        </div>
      </div>
    </main>
  );
}

export default About;

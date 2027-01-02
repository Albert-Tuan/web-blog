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
          <p className="subtitle">Nơi bạn ghi lại hành trình học lập trình của mình</p>
        </section>

        <section className="member-list fade-in" aria-label="Thành viên nhóm">
          {MEMBERS.map(member => <MemberCard key={member.github} {...member} />)}
        </section>

        <div className="about-content fade-in">
          <h2>DevDiary là gì?</h2>
          <p>
            Học lập trình ai cũng có lúc kẹt một lỗi cả buổi tối, sửa xong vài hôm sau lại quên mất cách làm.
            DevDiary là nơi để bạn ghi lại những lúc như vậy: hôm nay học gì, vướng ở đâu, gỡ ra sao.
          </p>
          <p>
            Bài bạn viết giúp chính bạn xem lại sau này, và biết đâu cứu được một người đang kẹt đúng chỗ đó.
            Bạn cũng có thể tìm bài theo chủ đề, bình luận hỏi thêm, hoặc mở gói Premium để đọc trọn các bài chuyên sâu.
          </p>
          <p><Link to="/blog">Đọc bài viết</Link> hoặc <Link to="/blog/new">viết bài đầu tiên</Link>.</p>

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

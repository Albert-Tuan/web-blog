import { Link } from 'react-router-dom';
import LogoIcon from './Logo';

export default function Footer() {
  return (
    <footer className="footer">
      <div className="container">
        <div className="footer-inner">
          <div>
            <p className="footer-logo"><LogoIcon /> DevDiary</p>
            <p>Nhật ký học lập trình — nơi ghi lại bài học thực tế, lỗi thường gặp và kinh nghiệm triển khai dự án cùng nhau.</p>
          </div>
          <nav aria-label="Khám phá DevDiary">
            <h2>Khám phá</h2>
            <ul>
              <li><Link to="/about">Giới thiệu</Link></li>
              <li><Link to="/contact">Liên hệ</Link></li>
              <li><Link to="/privacy">Chính sách riêng tư</Link></li>
            </ul>
          </nav>
          <nav aria-label="Chuyên mục chân trang">
            <h2>Nội dung</h2>
            <ul>
              <li><Link to="/blog">Bài viết</Link></li>
              <li><Link to="/premium">Premium</Link></li>
            </ul>
          </nav>
        </div>
        <p className="footer-copyright">&copy; DevDiary — Nhật ký lập trình. Bảo lưu mọi quyền.</p>
      </div>
    </footer>
  );
}

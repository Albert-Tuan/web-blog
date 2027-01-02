import { Link } from 'react-router-dom';

// Năm hiện tại tính một lần ở phạm vi module, không gọi Date trong lúc render.
const currentYear = new Date().getFullYear();

function Footer() {
  return (
    <footer className="footer">
      <div className="container">
        <p className="footer-logo">📔 DevDiary</p>
        <p>Nhật ký học lập trình, chia sẻ và phát triển cùng nhau</p>
        <p>
          Made by <a href="https://github.com/Albert-Tuan" target="_blank" rel="noopener noreferrer">DevDiary team</a>
        </p>
        <p><Link to="/privacy">Chính sách riêng tư</Link></p>
        <p className="footer-copyright">
          &copy; {currentYear} - All rights reserved
        </p>
      </div>
    </footer>
  );
}

export default Footer;

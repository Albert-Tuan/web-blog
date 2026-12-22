import Header from '../Header';
import Footer from '../Footer';

// Layout quản trị: dùng cho mọi route có layout === 'admin'.
// B0 chưa có màn admin thật nên chỉ là khung điều hướng; nội dung dashboard thuộc các bước sau.
export default function AdminLayout({ children }) {
  return (
    <div className="dd-layout dd-layout-admin">
      <Header />
      <main className="main-content">
        <div className="container">
          <p className="label dd-admin-banner" role="status">Khu vực quản trị DevDiary</p>
          {children}
        </div>
      </main>
      <Footer />
    </div>
  );
}

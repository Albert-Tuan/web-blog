import Header from '../Header';
import Footer from '../Footer';

// Layout công khai: Header (điều hướng theo manifest) trên, Footer dưới, nội dung ở giữa.
export default function SiteLayout({ children }) {
  return (
    <div className="dd-layout dd-layout-site">
      <Header />
      {children}
      <Footer />
    </div>
  );
}

import { Link } from 'react-router-dom';
import { AsyncState } from '../../shared';
import { servicesApi } from './api';
import { formatVnd } from './format';
import useApiData from './useApiData';
import './services.css';

function StatCard({ label, value, to, linkText }) {
  return (
    <section className="services-card">
      <h2>{label}</h2>
      <p className="services-number">{value}</p>
      <Link to={to}>{linkText}</Link>
    </section>
  );
}

export default function DashboardPage() {
  const { data, error, loading, retry } = useApiData(servicesApi.dashboard);

  return (
    <section className="dd-panel" aria-label="Tổng quan">
      <h1>Tổng quan</h1>
      <AsyncState loading={loading} error={error} onRetry={retry}>
        {data && (
          <div className="services-cards dashboard-cards">
            <StatCard label="Người dùng hoạt động" value={data.activeUsers} to="/admin/users" linkText="Xem người dùng" />
            <StatCard label="Bài viết đã đăng" value={data.publishedPosts} to="/blog" linkText="Xem bài viết" />
            <StatCard label="Đơn đã thanh toán" value={data.paidOrders} to="/admin/payments?status=Paid" linkText="Xem giao dịch" />
            <StatCard label="Doanh thu" value={formatVnd(data.revenueVnd)} to="/admin/payments?status=Paid" linkText="Xem giao dịch" />
            <StatCard label="Liên hệ mới" value={data.newContacts} to="/admin/contacts?status=New" linkText="Xem liên hệ" />
          </div>
        )}
      </AsyncState>
    </section>
  );
}

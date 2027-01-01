import { useState } from 'react';
import { Link } from 'react-router-dom';
import { apiError } from '../../api/client';
import { useAuth } from '../../auth/AuthContext';
import { AsyncState } from '../../shared';
import { servicesApi } from './api';
import { formatDate, formatVnd } from './format';
import useApiData from './useApiData';
import './services.css';

export default function PremiumPage() {
  const { user, isAuthenticated, status } = useAuth();
  const plan = useApiData(servicesApi.plan);
  const premium = useApiData(servicesApi.myPremium, isAuthenticated);
  // Một mã cho một lần định mua: mất mạng rồi bấm lại thì server vẫn chỉ tạo một đơn.
  const [requestId, setRequestId] = useState(() => crypto.randomUUID());
  const [buying, setBuying] = useState(false);
  const [error, setError] = useState('');

  const handleBuy = async () => {
    if (buying) return;
    setBuying(true);
    setError('');
    try {
      const order = await servicesApi.createPayment({ planCode: plan.data.code, clientRequestId: requestId });
      if (order.checkoutUrl) {
        window.location.assign(order.checkoutUrl);
        return; // Giữ nút khóa trong lúc trình duyệt chuyển sang cổng thanh toán.
      }
      // Đơn cũ đã xong hoặc quá giờ: lần bấm sau là một lần mua mới.
      setRequestId(crypto.randomUUID());
      setError(`Đơn ${order.orderRef} không còn thanh toán được. Bấm mua lần nữa để tạo đơn mới.`);
    } catch (err) {
      setError(apiError(err));
    }
    setBuying(false);
  };

  const isPremium = isAuthenticated && premium.data?.isPremium;

  return (
    <main className="main-content">
      <div className="container">
        <section className="page-header">
          <h1>⭐ Premium</h1>
          <p className="subtitle">Đọc trọn vẹn các bài viết chuyên sâu trên DevDiary.</p>
        </section>

        {isPremium && <p className="auth-hint" role="status">Premium của bạn còn hạn đến <strong>{formatDate(premium.data.activeUntil)}</strong>.</p>}
        {isAuthenticated && premium.error && <p className="api-error" role="alert">Không đọc được hạn Premium: {premium.error}</p>}

        <AsyncState loading={plan.loading} error={plan.error} onRetry={plan.retry}>
          {plan.data && (
            <div className="services-cards">
              <section className="services-card">
                <h2>Miễn phí</h2>
                <p className="services-number">0đ</p>
                <ul>
                  <li>Đọc mọi bài viết miễn phí</li>
                  <li>Viết bài của riêng bạn</li>
                  <li>Xem phần giới thiệu của bài Premium</li>
                </ul>
              </section>
              <section className="services-card">
                <h2>{plan.data.name}</h2>
                <p className="services-number">{formatVnd(plan.data.priceVnd)}</p>
                <ul>
                  <li>Tất cả quyền của gói Miễn phí</li>
                  <li>Đọc toàn văn bài Premium trong {plan.data.durationDays} ngày</li>
                  <li>Mua tiếp khi còn hạn thì cộng thêm ngày</li>
                </ul>
                {error && <p className="api-error" role="alert">{error}</p>}
                {status !== 'loading' && !isAuthenticated && (
                  <Link className="dd-btn" to="/login" state={{ from: '/premium' }}>Đăng nhập để mua</Link>
                )}
                {isAuthenticated && user?.role === 'Admin' && <p>Admin đã đọc được mọi bài, không cần mua.</p>}
                {isAuthenticated && user?.role !== 'Admin' && (
                  <button type="button" className="dd-btn" disabled={buying || !plan.data.isActive} onClick={handleBuy}>
                    {!plan.data.isActive ? 'Tạm ngừng bán' : buying ? 'Đang chuyển sang VNPAY…' : isPremium ? 'Gia hạn qua VNPAY' : 'Mua qua VNPAY'}
                  </button>
                )}
              </section>
            </div>
          )}
        </AsyncState>
        <p>Thanh toán một lần, DevDiary không tự gia hạn và không tự thu tiền. Đây là đồ án môn học, cổng thanh toán chạy ở chế độ thử nghiệm.</p>
      </div>
    </main>
  );
}

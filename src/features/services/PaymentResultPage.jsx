import { useEffect, useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { apiError } from '../../api/client';
import { useAuth } from '../../auth/AuthContext';
import { AsyncState } from '../../shared';
import { servicesApi } from './api';
import { formatDate, formatVnd } from './format';

const POLL_MS = 3000;
const MAX_POLLS = 10;

// Kết quả của một đơn, luôn hỏi server chứ không tin tham số trên URL.
// Đơn còn Pending thì hỏi lại mỗi 3 giây, tối đa 10 lần.
function OrderResult({ orderRef }) {
  const [payment, setPayment] = useState(null);
  const [error, setError] = useState('');
  const [polls, setPolls] = useState(0);
  const [activeUntil, setActiveUntil] = useState(null);

  useEffect(() => {
    const controller = new AbortController();
    const timer = setTimeout(async () => {
      try {
        const result = await servicesApi.myPayment(orderRef, { signal: controller.signal });
        if (result.status === 'Paid') {
          const premium = await servicesApi.myPremium({ signal: controller.signal });
          setActiveUntil(premium.activeUntil);
        }
        setPayment(result);
        setError('');
        if (result.status === 'Pending' && polls < MAX_POLLS) setPolls(polls + 1);
      } catch (err) {
        if (!controller.signal.aborted) setError(apiError(err));
      }
    }, polls === 0 ? 0 : POLL_MS);
    return () => { clearTimeout(timer); controller.abort(); };
  }, [orderRef, polls]);

  return (
    <AsyncState loading={!payment && !error} error={error}
      onRetry={() => { setError(''); setPolls(value => value + 1); }}>
      {payment?.status === 'Paid' && (
        <div role="status">
          <h2>Thanh toán thành công</h2>
          <p>Đơn {payment.orderRef}, {formatVnd(payment.amountVnd)}. Premium của bạn có hạn đến <strong>{formatDate(activeUntil)}</strong>.</p>
          <p><Link to="/blog">Đọc bài viết</Link></p>
        </div>
      )}
      {payment?.status === 'Failed' && (
        <div role="status">
          <h2>Thanh toán không thành công</h2>
          <p>Đơn {payment.orderRef} chưa được thanh toán và Premium chưa mở.</p>
          <p><Link to="/premium">Thử mua lại</Link></p>
        </div>
      )}
      {payment?.status === 'Pending' && (
        <div role="status">
          <h2>Đang chờ xác nhận</h2>
          <p>{polls < MAX_POLLS
            ? 'Đang chờ VNPAY xác nhận đơn hàng…'
            : 'VNPAY chưa gửi xác nhận. Nếu bạn đã trả tiền, hãy xem lại trong lịch sử sau ít phút; nếu đã hủy thì không cần làm gì.'}</p>
        </div>
      )}
      <p><Link to="/account/payments">Xem lịch sử giao dịch</Link></p>
    </AsyncState>
  );
}

export default function PaymentResultPage() {
  const [params] = useSearchParams();
  const { isAuthenticated, status, error, refresh } = useAuth();
  const orderRef = params.get('orderRef');

  return (
    <main className="main-content">
      <div className="container">
        <section className="page-header"><h1>Kết quả thanh toán</h1></section>
        {/* Vừa quay về từ VNPAY: đợi kiểm tra phiên xong rồi mới kết luận chưa đăng nhập. */}
        <AsyncState loading={status === 'loading'} error={status === 'error' ? error : ''} onRetry={refresh}>
          {!orderRef ? <p role="alert" className="api-error">Thiếu mã đơn hàng.</p>
            : isAuthenticated ? <OrderResult key={orderRef} orderRef={orderRef} />
            : <p>Hãy <Link to="/login" state={{ from: `/payment/result?orderRef=${encodeURIComponent(orderRef)}` }}>đăng nhập</Link> bằng tài khoản đã mua để xem kết quả.</p>}
        </AsyncState>
      </div>
    </main>
  );
}

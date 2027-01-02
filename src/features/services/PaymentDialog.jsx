import { useEffect, useState } from 'react';
import { apiError } from '../../api/client';
import { AsyncState } from '../../shared';
import Dialog from './Dialog';
import { formatDate, formatVnd } from './format';
import { PAYMENT_LABELS } from './paymentStatus';

// Chi tiết một giao dịch, chỉ xem. load là API của chủ đơn hoặc của Admin.
export default function PaymentDialog({ orderRef, load, onClose }) {
  const [payment, setPayment] = useState(null);
  const [error, setError] = useState('');

  useEffect(() => {
    const controller = new AbortController();
    load(orderRef, { signal: controller.signal })
      .then(setPayment)
      .catch(err => { if (!controller.signal.aborted) setError(apiError(err)); });
    return () => controller.abort();
  }, [orderRef, load]);

  return (
    <Dialog title={`Giao dịch ${orderRef}`} onClose={onClose}>
      <AsyncState loading={!payment && !error} error={error}>
        {payment && (
          <>
            {payment.userId && <p><strong>Mã người mua:</strong> {payment.userId}</p>}
            <p><strong>Gói:</strong> {payment.planCode} ({payment.durationDays} ngày)</p>
            <p><strong>Số tiền:</strong> {formatVnd(payment.amountVnd)}</p>
            <p><strong>Trạng thái:</strong> <span className="dd-badge">{PAYMENT_LABELS[payment.status]}</span></p>
            <p><strong>Tạo lúc:</strong> {formatDate(payment.createdAt)}</p>
            <p><strong>Thanh toán lúc:</strong> {formatDate(payment.paidAt)}</p>
            <p><strong>Kỳ Premium:</strong> {payment.startsAt ? `${formatDate(payment.startsAt)} → ${formatDate(payment.endsAt)}` : 'Chưa có'}</p>
            {payment.provider && <p><strong>Mã giao dịch {payment.provider}:</strong> {payment.providerTxnId ?? 'Chưa có'}</p>}
          </>
        )}
      </AsyncState>
    </Dialog>
  );
}

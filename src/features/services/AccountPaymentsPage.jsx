import { useCallback, useState } from 'react';
import { Link } from 'react-router-dom';
import { AsyncState } from '../../shared';
import { servicesApi } from './api';
import { formatDate, formatVnd } from './format';
import ListPage from './ListPage';
import PaymentDialog from './PaymentDialog';
import { PAYMENT_FILTERS, PAYMENT_LABELS, PAYMENT_SORTS } from './paymentStatus';
import useApiData from './useApiData';
import useListPage from './useListPage';
import './services.css';

const COLUMNS = ['Mã đơn', 'Số tiền', 'Trạng thái', 'Ngày tạo', 'Thao tác'];

export default function AccountPaymentsPage() {
  const premium = useApiData(servicesApi.myPremium);
  const list = useListPage(servicesApi.myPayments);
  const [selected, setSelected] = useState('');
  const closeDialog = useCallback(() => setSelected(''), []);

  return (
    <main className="main-content">
      <div className="container">
        <section className="dd-panel" aria-label="Premium và giao dịch">
          <h1>Premium của tôi</h1>
          <AsyncState loading={premium.loading} error={premium.error} onRetry={premium.retry}>
            <p>
              {premium.data?.isPremium
                ? <>Premium còn hạn đến <strong>{formatDate(premium.data.activeUntil)}</strong>. <Link to="/premium">Gia hạn</Link></>
                : <>Bạn chưa có Premium hoặc đã hết hạn. <Link to="/premium">Xem gói Premium</Link></>}
            </p>
          </AsyncState>

          <h2>Lịch sử giao dịch</h2>
          <ListPage list={list} filters={PAYMENT_FILTERS} sorts={PAYMENT_SORTS} columns={COLUMNS} renderRow={payment => (
            <tr key={payment.id}>
              <td>{payment.orderRef}</td>
              <td>{formatVnd(payment.amountVnd)}</td>
              <td><span className="dd-badge">{PAYMENT_LABELS[payment.status]}</span></td>
              <td>{formatDate(payment.createdAt)}</td>
              <td><button type="button" className="dd-btn dd-btn-ghost" onClick={() => setSelected(payment.orderRef)}>Xem</button></td>
            </tr>
          )} />
          {selected && <PaymentDialog orderRef={selected} load={servicesApi.myPayment} onClose={closeDialog} />}
        </section>
      </div>
    </main>
  );
}

import { useCallback, useState } from 'react';
import { servicesApi } from './api';
import { formatDate, formatVnd } from './format';
import ListPage from './ListPage';
import PaymentDialog from './PaymentDialog';
import { PAYMENT_FILTERS, PAYMENT_LABELS, PAYMENT_SORTS } from './paymentStatus';
import useListPage from './useListPage';

const COLUMNS = ['Mã đơn', 'Mã người mua', 'Số tiền', 'Trạng thái', 'Ngày tạo', 'Thao tác'];

// Admin chỉ xem và đối chiếu. Trạng thái do cổng thanh toán xác nhận nên không có nút duyệt tay.
export default function AdminPaymentsPage() {
  const list = useListPage(servicesApi.payments);
  const [selected, setSelected] = useState('');
  const closeDialog = useCallback(() => setSelected(''), []);

  return (
    <section className="dd-panel" aria-label="Quản lý giao dịch">
      <h1>Giao dịch</h1>
      <p>Tìm theo mã đơn hoặc mã người mua.</p>
      <ListPage list={list} filters={PAYMENT_FILTERS} sorts={PAYMENT_SORTS} columns={COLUMNS} renderRow={payment => (
        <tr key={payment.id}>
          <td>{payment.orderRef}</td>
          <td>{payment.userId}</td>
          <td>{formatVnd(payment.amountVnd)}</td>
          <td><span className="dd-badge">{PAYMENT_LABELS[payment.status]}</span></td>
          <td>{formatDate(payment.createdAt)}</td>
          <td><button type="button" className="dd-btn dd-btn-ghost" onClick={() => setSelected(payment.orderRef)}>Xem</button></td>
        </tr>
      )} />
      {selected && <PaymentDialog orderRef={selected} load={servicesApi.payment} onClose={closeDialog} />}
    </section>
  );
}

import { useCallback, useState } from 'react';
import { servicesApi } from './api';
import ContactDialog from './ContactDialog';
import { STATUS_LABELS } from './contactStatus';
import { formatDate } from './format';
import ListPage from './ListPage';
import useListPage from './useListPage';

const FILTERS = [
  { key: 'status', label: 'Trạng thái', options: Object.entries(STATUS_LABELS).map(([value, label]) => ({ value, label })) },
];
const SORTS = [
  { value: 'createdAt|desc', label: 'Mới nhất trước' },
  { value: 'createdAt|asc', label: 'Cũ nhất trước' },
  { value: 'name|asc', label: 'Tên A–Z' },
  { value: 'name|desc', label: 'Tên Z–A' },
  { value: 'status|asc', label: 'Trạng thái: mới trước' },
  { value: 'status|desc', label: 'Trạng thái: đã xử lý trước' },
];
const COLUMNS = ['Mã', 'Người gửi', 'Chủ đề', 'Trạng thái', 'Ngày gửi', 'Thao tác'];

export default function AdminContactsPage() {
  const list = useListPage(servicesApi.contacts);
  const [selectedId, setSelectedId] = useState(null);
  const closeDialog = useCallback(() => setSelectedId(null), []);

  return (
    <section className="dd-panel" aria-label="Quản lý liên hệ">
      <h1>Liên hệ</h1>
      <ListPage list={list} filters={FILTERS} sorts={SORTS} columns={COLUMNS} renderRow={contact => (
        <tr key={contact.id}>
          <td>#{contact.id}</td>
          <td>{contact.name}<br />{contact.email}</td>
          <td>{contact.subject}</td>
          <td><span className="dd-badge">{STATUS_LABELS[contact.status]}</span></td>
          <td>{formatDate(contact.createdAt)}</td>
          <td><button type="button" className="dd-btn dd-btn-ghost" onClick={() => setSelectedId(contact.id)}>Xem</button></td>
        </tr>
      )} />
      {selectedId && <ContactDialog key={selectedId} id={selectedId} onClose={closeDialog} onUpdated={list.refresh} />}
    </section>
  );
}

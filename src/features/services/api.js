import { api } from '../../api/client';

// Các lời gọi API của module Services. Cookie và mã chống CSRF do api/client.js tự gắn.
export const servicesApi = {
  sendContact: data => api.post('/contacts', data).then(response => response.data),
  contacts: (params, config = {}) => api.get('/admin/contacts', { params, ...config }).then(response => response.data),
  contact: (id, config = {}) => api.get(`/admin/contacts/${id}`, config).then(response => response.data),
  setContactStatus: (id, data) => api.put(`/admin/contacts/${id}/status`, data).then(response => response.data),
};

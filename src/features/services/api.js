import { api } from '../../api/client';

// Các lời gọi API của module Services. Cookie và mã chống CSRF do api/client.js tự gắn.
export const servicesApi = {
  sendContact: data => api.post('/contacts', data).then(response => response.data),
  contacts: (params, config = {}) => api.get('/admin/contacts', { params, ...config }).then(response => response.data),
  contact: (id, config = {}) => api.get(`/admin/contacts/${id}`, config).then(response => response.data),
  setContactStatus: (id, data) => api.put(`/admin/contacts/${id}/status`, data).then(response => response.data),

  plan: (config = {}) => api.get('/premium/plan', config).then(response => response.data),
  myPremium: (config = {}) => api.get('/me/premium', config).then(response => response.data),
  createPayment: data => api.post('/payments', data).then(response => response.data),
  myPayments: (params, config = {}) => api.get('/me/payments', { params, ...config }).then(response => response.data),
  myPayment: (orderRef, config = {}) => api.get(`/me/payments/${encodeURIComponent(orderRef)}`, config).then(response => response.data),

  dashboard: (config = {}) => api.get('/admin/dashboard', config).then(response => response.data),
  payments: (params, config = {}) => api.get('/admin/payments', { params, ...config }).then(response => response.data),
  payment: (orderRef, config = {}) => api.get(`/admin/payments/${encodeURIComponent(orderRef)}`, config).then(response => response.data),
};

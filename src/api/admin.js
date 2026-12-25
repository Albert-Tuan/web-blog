import { api } from '../api/client';

// API quản trị tài khoản (TV1/P4). Không gửi callerId hay role từ client;
// mọi quyền được suy từ phiên đã xác minh ở backend.
export const adminApi = {
  users: (params, config = {}) => api.get('/admin/users', { params, ...config }).then(response => response.data),
  admins: (params, config = {}) => api.get('/admin/admins', { params, ...config }).then(response => response.data),
  user: id => api.get(`/admin/users/${id}`).then(response => response.data),
  createAdmin: data => api.post('/admin/admins', data).then(response => response.data),
  updateUser: (id, data) => api.put(`/admin/users/${id}`, data).then(response => response.data),
  setActive: (id, data) => api.put(`/admin/users/${id}/active`, data).then(response => response.data),
  setRole: (id, data) => api.put(`/admin/users/${id}/role`, data).then(response => response.data),
  resetAdminPassword: (id, data) => api.put(`/admin/admins/${id}/password`, data),
  deleteUser: (id, version) => api.delete(`/admin/users/${id}`, { params: { version } }),
  roles: (params, config = {}) => api.get('/admin/roles', { params, ...config }).then(response => response.data),
};

import { api } from './client';

export const postsApi = {
  list: (params = {}, signal) =>
    api.get('/posts', { params, signal }).then(response => response.data),
  get: (id, signal) =>
    api.get(`/posts/${id}`, { signal }).then(response => response.data),
  listMine: (params = {}, signal) =>
    api.get('/me/posts', { params, signal }).then(response => response.data),
  getMine: (id, signal) =>
    api.get(`/me/posts/${id}`, { signal }).then(response => response.data),
  create: (post) =>
    api.post('/posts', post).then(response => response.data),
  update: (id, post) =>
    api.put(`/posts/${id}`, post).then(response => response.data),
  remove: (id, version) =>
    api.delete(`/posts/${id}`, { params: { version } }),

  adminList: (params = {}, signal) =>
    api.get('/admin/posts', { params, signal }).then(response => response.data),
  adminGet: (id, signal) =>
    api.get(`/admin/posts/${id}`, { signal }).then(response => response.data),
  adminUpdate: (id, post) =>
    api.put(`/admin/posts/${id}`, post).then(response => response.data),
  adminRemove: (id, version) =>
    api.delete(`/admin/posts/${id}`, { params: { version } }),
  adminSetVisibility: (id, payload) =>
    api.put(`/admin/posts/${id}/visibility`, payload).then(response => response.data),
  adminSetPremium: (id, payload) =>
    api.put(`/admin/posts/${id}/premium`, payload).then(response => response.data),
};

export const categoriesApi = {
  list: (params = {}, signal) =>
    api.get('/categories', { params, signal }).then(response => response.data),
  adminList: (params = {}, signal) =>
    api.get('/admin/categories', { params, signal }).then(response => response.data),
  adminCreate: (payload) =>
    api.post('/admin/categories', payload).then(response => response.data),
  adminUpdate: (id, payload) =>
    api.put(`/admin/categories/${id}`, payload).then(response => response.data),
  adminRemove: (id, version) =>
    api.delete(`/admin/categories/${id}`, { params: { version } }),
};

export const getTags = (params = {}, signal) => {
  // Cho phép gọi kiểu cũ useApi(getTags) nơi tham số đầu tiên là AbortSignal.
  if (params && typeof params.aborted === 'boolean') {
    return api.get('/tags', { signal: params }).then(response => response.data);
  }
  return api.get('/tags', { params, signal }).then(response => response.data);
};

export const commentsApi = {
  listForPost: (postId, params = {}, signal) =>
    api.get(`/posts/${postId}/comments`, { params, signal }).then(response => response.data),
  create: (postId, payload) =>
    api.post(`/posts/${postId}/comments`, payload).then(response => response.data),
  update: (id, payload) =>
    api.put(`/comments/${id}`, payload).then(response => response.data),
  remove: (id, version) =>
    api.delete(`/comments/${id}`, { params: { version } }),
  adminList: (params = {}, signal) =>
    api.get('/admin/comments', { params, signal }).then(response => response.data),
};

export const mediaApi = {
  uploadImage: (file) => {
    const formData = new FormData();
    formData.append('file', file);
    return api.post('/media/images', formData).then(response => response.data);
  },
};

export function formatPostDate(value) {
  if (!value) return 'Chưa xuất bản';
  return new Date(value).toLocaleDateString('vi-VN');
}

export function formatDateTime(value) {
  if (!value) return '—';
  return new Date(value).toLocaleString('vi-VN');
}

export function formatPublicAuthor(author, authorId) {
  const trimmed = typeof author === 'string' ? author.trim() : '';
  if (!trimmed || trimmed.includes('@')) {
    return authorId ? `Thành viên ${authorId}` : 'Thành viên';
  }
  return trimmed;
}

import { api } from './client';

export const authApi = {
  register: credentials => api.post('/auth/register', credentials).then(response => response.data),
  verifyEmail: token => api.post('/auth/verify-email', { token }),
  resendVerification: email => api.post('/auth/resend-verification', { email }),
  login: credentials => api.post('/auth/login', credentials).then(response => response.data),
  adminLogin: credentials => api.post('/auth/admin-login', credentials).then(response => response.data),
  me: () => api.get('/auth/me').then(response => response.data),
  logout: () => api.post('/auth/logout'),
  profile: () => api.get('/me/profile').then(response => response.data),
  updateProfile: data => api.put('/me/profile', data).then(response => response.data),
  changePassword: data => api.put('/me/password', data),
};

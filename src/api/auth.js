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
  googleConfig: () => api.get('/auth/google/config').then(response => response.data),
  googleStartUrl: (audience = 'site', returnUrl) => {
    const url = new URL(`${api.defaults.baseURL}/auth/google/start`, window.location.origin);
    url.searchParams.set('audience', audience);
    if (returnUrl) url.searchParams.set('returnUrl', returnUrl);
    return url.toString();
  },
  getGoogleLinkStatus: () => api.get('/me/google/link').then(response => response.data),
  startGoogleLink: () => api.post('/me/google/link').then(response => response.data),
  unlinkGoogle: () => api.delete('/me/google/link'),
  passwordSetupStart: () => api.post('/me/password/setup-start').then(response => response.data),
  passwordSetup: data => api.post('/me/password/setup', { newPassword: data.newPassword }),
};

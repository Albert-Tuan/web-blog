import axios from 'axios';

export const api = axios.create({
  baseURL: import.meta.env.VITE_API_BASE_URL || 'http://localhost:5080/api',
  timeout: 10000,
  withCredentials: true,
});

// Fetch a token for the current cookie identity before every state-changing request.
// Do not cache it across login/logout: antiforgery tokens are identity-bound.
api.interceptors.request.use(async config => {
  if (['post', 'put', 'patch', 'delete'].includes(config.method?.toLowerCase())) {
    const { data } = await api.get('/auth/csrf', { signal: config.signal });
    config.headers.set('X-CSRF-TOKEN', data.token);
  }
  return config;
});

api.interceptors.response.use(response => response, error => {
  if (error.response?.status === 401 && !error.config?.url?.startsWith('/auth/')) {
    window.dispatchEvent(new Event('webblog:unauthorized'));
  }
  return Promise.reject(error);
});

export function apiError(error) {
  const problem = error.response?.data;
  const status = error.response?.status;
  if (problem?.errors) return Object.values(problem.errors).flat().join(' ');
  if (status === 400) return problem?.title || 'Dữ liệu không hợp lệ. Vui lòng kiểm tra lại.';
  if (status === 401) return problem?.title || 'Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.';
  if (status === 403) return problem?.title || 'Bạn không có quyền thực hiện thao tác này.';
  if (status === 404) return problem?.title || 'Không tìm thấy dữ liệu được yêu cầu.';
  if (status === 409) return problem?.title || 'Dữ liệu đã thay đổi hoặc bị trùng. Hãy tải lại rồi thử lại.';
  if (status === 429) return 'Bạn thử quá nhiều lần. Vui lòng chờ một phút rồi thử lại.';
  if (status === 503) return problem?.title || 'Dịch vụ tạm thời gián đoạn. Vui lòng thử lại sau.';
  if (!error.response) return 'Không kết nối được API. Kiểm tra backend và VITE_API_BASE_URL.';
  return problem?.detail || problem?.title || 'Yêu cầu thất bại. Vui lòng thử lại.';
}

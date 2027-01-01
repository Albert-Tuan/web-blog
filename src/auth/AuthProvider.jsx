import { useCallback, useEffect, useRef, useState } from 'react';
import { authApi } from '../api/auth';
import { apiError } from '../api/client';
import { AuthContext } from './AuthContext';
import { cacheUser, readCachedUser, USER_STORAGE_KEY } from './userStorage';

// Tách initial loading (chặn route lần đầu) khỏi background refresh (giữ protected
// component mounted khi focus/storage đồng bộ nền). Cache localStorage chỉ để hiển thị
// tạm, không bao giờ thay cho xác thực /auth/me từ backend.
export default function AuthProvider({ children }) {
  const [user, setUser] = useState(readCachedUser);
  const [status, setStatus] = useState('loading');
  const [error, setError] = useState('');
  const [backgroundError, setBackgroundError] = useState('');
  const generation = useRef(0);

  const applyUser = useCallback(next => {
    setUser(next);
    cacheUser(next);
    setStatus(next ? 'authenticated' : 'anonymous');
    setError('');
    setBackgroundError('');
  }, []);

  const refreshing = useRef(false);
  const refresh = useCallback(async (background = false) => {
    const current = ++generation.current;
    if (background) setBackgroundError('');
    else { setStatus('loading'); setError(''); }
    try {
      const verified = await authApi.me();
      if (current === generation.current) applyUser(verified);
    } catch (err) {
      if (current !== generation.current) return;
      if (err.response?.status === 401) applyUser(null);
      else if (background) {
        // Lỗi server tạm thời khi refresh nền: giữ phiên/form đang nhập, báo lỗi để thử lại.
        setBackgroundError(apiError(err));
      } else {
        setStatus('error');
        setError(apiError(err));
      }
    }
  }, [applyUser]);

  const refreshBackground = useCallback(() => {
    if (refreshing.current) return Promise.resolve();
    refreshing.current = true;
    return refresh(true).finally(() => { refreshing.current = false; });
  }, [refresh]);

  useEffect(() => {
    let active = true;
    // Initial load luôn chặn route bằng status='loading' (không tin cache localStorage),
    // còn focus/storage về sau chỉ refresh nền để giữ form/dialog đang nhập.
    Promise.resolve().then(() => { if (active) refresh(false); });
    const cancelPending = () => { ++generation.current; };
    const sync = event => {
      if (event.key === USER_STORAGE_KEY || event.key === null) refreshBackground();
    };
    const expired = () => { ++generation.current; applyUser(null); };
    window.addEventListener('storage', sync);
    window.addEventListener('webblog:unauthorized', expired);
    window.addEventListener('focus', refreshBackground);
    return () => {
      active = false;
      cancelPending();
      window.removeEventListener('storage', sync);
      window.removeEventListener('webblog:unauthorized', expired);
      window.removeEventListener('focus', refreshBackground);
    };
  }, [refresh, refreshBackground, applyUser]);

  // P2: register trả 202 chờ xác minh, KHÔNG gọi authenticate/applyUser/cache.
  async function register(credentials) {
    return authApi.register(credentials);
  }

  async function authenticate(method, credentials) {
    const current = ++generation.current;
    const result = await authApi[method](credentials);
    if (current === generation.current) applyUser(result);
    else await refresh(true);
    return result;
  }

  async function logout() {
    ++generation.current;
    await authApi.logout();
    ++generation.current;
    applyUser(null);
  }

  return <AuthContext.Provider value={{
    user, status, error, backgroundError, refresh,
    isAuthenticated: status === 'authenticated',
    login: credentials => authenticate('login', credentials),
    adminLogin: credentials => authenticate('adminLogin', credentials),
    register, logout,
  }}>{children}</AuthContext.Provider>;
}

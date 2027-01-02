import { useCallback, useEffect, useState } from 'react';
import { apiError } from '../../api/client';

// Tải dữ liệu một lần khi mở trang. load là hàm trong servicesApi; enabled=false thì chưa gọi.
export default function useApiData(load, enabled = true) {
  const [data, setData] = useState(null);
  const [error, setError] = useState('');
  const [reload, setReload] = useState(0);

  useEffect(() => {
    if (!enabled) return;
    const controller = new AbortController();
    load({ signal: controller.signal })
      .then(result => { setData(result); setError(''); })
      .catch(err => { if (!controller.signal.aborted) setError(apiError(err)); });
    return () => controller.abort();
  }, [load, enabled, reload]);

  const retry = useCallback(() => { setError(''); setReload(value => value + 1); }, []);
  return { data, error, loading: enabled && !data && !error, retry };
}

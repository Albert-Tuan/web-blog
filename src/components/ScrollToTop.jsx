import { useEffect } from 'react';
import { useLocation, useNavigationType } from 'react-router-dom';

// Sang trang khác thì về đầu trang. Chỉ đổi bộ lọc (?q=...) thì đứng yên;
// bấm Back/Forward (POP) thì để trình duyệt tự đưa về chỗ cũ.
export default function ScrollToTop() {
  const { pathname } = useLocation();
  const navigationType = useNavigationType();

  useEffect(() => {
    if (navigationType !== 'POP') window.scrollTo({ top: 0, behavior: 'instant' });
  }, [pathname, navigationType]);

  return null;
}

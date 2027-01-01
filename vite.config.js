import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'

// https://vite.dev/config/
export default defineConfig({
  plugins: [react(), {
    name: 'react-dedupe',
    config() { return { resolve: { alias: { react: new URL('./node_modules/react', import.meta.url).pathname } } }; },
  }],
  // Luôn phân giải React về một bản duy nhất trong worktree này để tránh
  // "Invalid hook call" khi Vite tối ưu dependency từ node_modules cha.
  resolve: { dedupe: ['react', 'react-dom', 'react-router', 'react-router-dom'] },
  server: {
    port: 5173,
    strictPort: true,
    // Dev qua proxy: gọi /api tương đối để ảnh và URL tương đối chạy đúng.
    // Giữ nguyên hành vi cũ khi chạy trực tiếp với VITE_API_BASE_URL=http://localhost:5080/api.
    proxy: {
      '/api': {
        target: process.env.VITE_PROXY_TARGET || 'http://localhost:5080',
        changeOrigin: false,
      },
    },
  },
})

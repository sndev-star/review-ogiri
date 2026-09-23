import react from '@vitejs/plugin-react'
import { defineConfig } from 'vitest/config'

export default defineConfig({
  plugins: [react()],
  server: {
    port: 5174,
    strictPort: true,
    // 開発中も画面からは同一オリジンの/apiを使い、Cookieと画像URLを本番と揃える。
    proxy: { '/api': 'http://localhost:5275' },
  },
  test: {
    environment: 'jsdom',
    setupFiles: './src/test/setup.ts',
    passWithNoTests: false,
  },
})

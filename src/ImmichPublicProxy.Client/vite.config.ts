import { defineConfig } from 'vite'
import vue from '@vitejs/plugin-vue'
import tailwindcss from '@tailwindcss/postcss'
import path from 'node:path'

const BACKEND = 'http://localhost:5080'

export default defineConfig({
  plugins: [vue()],
  css: {
    postcss: {
      plugins: [tailwindcss()],
    },
  },
  resolve: {
    alias: {
      '@': path.resolve(__dirname, 'src'),
    },
  },
  build: {
    outDir: path.resolve(__dirname, '../ImmichPublicProxy.Server/wwwroot'),
    emptyOutDir: true,
    sourcemap: true,
  },
  server: {
    port: 5173,
    proxy: {
      '/share': { target: BACKEND, changeOrigin: false, ws: false },
      '/s': { target: BACKEND, changeOrigin: false },
      '/api': { target: BACKEND, changeOrigin: false },
      '/healthcheck': { target: BACKEND, changeOrigin: false },
    },
  },
})

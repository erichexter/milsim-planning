/// <reference types="vitest" />
import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'
import tailwindcss from '@tailwindcss/vite'
import path from 'path'

// Planning lives at blufor.hexception.com/plan (Q1): same origin as Tracking web, one session.
// In dev, `vite` proxies /plan/api to the Planning API and /airsoft-api to Tracking (or the fake).
export default defineConfig({
  base: '/plan/',
  plugins: [react(), tailwindcss()],
  resolve: {
    alias: { '@': path.resolve(__dirname, './src') },
  },
  build: {
    // Inline nothing: every asset is a file, so the CSP needs no 'unsafe-inline' or data: scripts.
    assetsInlineLimit: 0,
  },
  server: {
    port: 5173,
    proxy: {
      '/plan/api': process.env.PLANNING_API_URL ?? 'http://localhost:5166',
      '/airsoft-api': {
        target: process.env.TRACKING_URL ?? 'http://localhost:7199',
        rewrite: (p) => p.replace(/^\/airsoft-api/, ''),
      },
    },
  },
  test: {
    environment: 'happy-dom',
    globals: true,
    setupFiles: ['./src/test/setup.ts'],
    include: ['src/**/*.test.{ts,tsx}'],
    // The map-editor package is ESM and imports the CommonJS `mgrs` by name. Node cannot do that when
    // vitest loads the package as an external dependency, so vitest transforms it like app code (#1046).
    server: { deps: { inline: ['@erichexter/map-editor'] } },
  },
})

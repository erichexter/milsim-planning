import { defineConfig, devices } from '@playwright/test';

export const API = process.env.API_URL || 'http://localhost:5000';
export const BASE = process.env.BASE_URL || 'http://localhost:5173';

export default defineConfig({
  testDir: '.',
  timeout: 30000,
  use: {
    headless: true,
    baseURL: BASE,
  },
  projects: [{ name: 'chromium', use: { ...devices['Desktop Chrome'] } }],
});

import { defineConfig, devices } from '@playwright/test'

// Runs against a running stack (docker compose: edge + Planning + fake Tracking), never a fixed port in CI:
// PLANNING_URL comes from `docker compose port edge 80`.
export default defineConfig({
  testDir: './e2e',
  timeout: 30_000,
  // CI shares wolf-prime with live services; under load a single API round trip has taken >5 s (2026-12-06:
  // "Email confirmed" was on the page in the failure snapshot, just after the 5 s default ran out).
  expect: { timeout: process.env.CI ? 15_000 : 5_000 },
  retries: 0,
  workers: 1,
  reporter: [['list']],
  use: {
    baseURL: process.env.PLANNING_URL ?? 'http://127.0.0.1:5390',
    trace: 'retain-on-failure',
  },
  projects: [{ name: 'chromium', use: { ...devices['Desktop Chrome'], viewport: { width: 1440, height: 900 } } }],
})

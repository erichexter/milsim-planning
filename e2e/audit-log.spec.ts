import { test, expect, request as playwrightRequest } from '@playwright/test';

const API = process.env.API_URL || 'http://localhost:5000';
const BASE = process.env.BASE_URL || 'http://localhost:5173';

async function getCommanderToken(): Promise<string> {
  const ctx = await playwrightRequest.newContext();
  const res = await ctx.post(`${API}/api/auth/login`, {
    data: { email: 'commander@dev.local', password: 'DevPass123!' },
  });
  const body = await res.json();
  await ctx.dispose();
  return body.token;
}

async function setupEvent(token: string) {
  const ctx = await playwrightRequest.newContext({
    extraHTTPHeaders: { Authorization: `Bearer ${token}` },
  });

  const eventRes = await ctx.post(`${API}/api/events`, {
    data: { name: `E2E Audit Test ${Date.now()}` },
  });
  const event = await eventRes.json();
  const eventId = event.id;

  const platoonRes = await ctx.post(`${API}/api/events/${eventId}/platoons`, {
    data: { name: 'Alpha Platoon', order: 1 },
  });
  const platoon = await platoonRes.json();
  const platoonId = platoon.id;

  const squadRes = await ctx.post(`${API}/api/platoons/${platoonId}/squads`, {
    data: { name: 'Alpha 1', order: 1 },
  });
  const squad = await squadRes.json();
  const squadId = squad.id;

  await ctx.dispose();
  return { eventId, platoonId, squadId };
}

async function seedAuth(page: any, token: string) {
  await page.goto(BASE);
  await page.evaluate((t: string) => {
    localStorage.setItem('milsim_token', t);
  }, token);
}

test.describe('Audit Log — Sprint 13 E2E', () => {
  let token: string;
  let eventId: string;
  let squadId: string;

  test.beforeAll(async () => {
    token = await getCommanderToken();
    const setup = await setupEvent(token);
    eventId = setup.eventId;
    squadId = setup.squadId;
  });

  test('TC-ML-1: Audit log page loads with empty state', async ({ page }) => {
    await seedAuth(page, token);
    await page.goto(`${BASE}/events/${eventId}/audit-log`);
    await expect(page.getByText('Frequency Assignment Audit Log')).toBeVisible();
    await expect(page.getByText('No audit log entries found.')).toBeVisible();
    await expect(page.getByPlaceholder('Filter by unit name...')).toBeVisible();
  });

  test('TC-ML-2: Assigning frequency creates audit log entry', async ({ page, request }) => {
    await request.put(`${API}/api/squads/${squadId}/frequencies`, {
      headers: { Authorization: `Bearer ${token}` },
      data: { primaryFrequency: '143.500', backupFrequency: '144.500' },
    });

    await seedAuth(page, token);
    await page.goto(`${BASE}/events/${eventId}/audit-log`);
    await expect(page.getByText('Frequency Assignment Audit Log')).toBeVisible();
    await expect(page.locator('[data-testid="audit-table-row"]').or(page.getByRole('row')).nth(1)).toBeVisible({ timeout: 8000 });
    await expect(page.getByText('Alpha 1').first()).toBeVisible();
    await expect(page.getByText('143.500')).toBeVisible();
    await expect(page.getByText('created')).toBeVisible();
  });

  test('TC-ML-3: Updating frequency shows updated action', async ({ page, request }) => {
    await request.put(`${API}/api/squads/${squadId}/frequencies`, {
      headers: { Authorization: `Bearer ${token}` },
      data: { primaryFrequency: '160.000', backupFrequency: '161.000' },
    });

    await seedAuth(page, token);
    await page.goto(`${BASE}/events/${eventId}/audit-log`);
    await expect(page.getByText('updated')).toBeVisible({ timeout: 8000 });
    await expect(page.getByText('160.000')).toBeVisible();
  });

  test('TC-ML-4: Filter by unit name works', async ({ page }) => {
    await seedAuth(page, token);
    await page.goto(`${BASE}/events/${eventId}/audit-log`);
    await expect(page.getByText('Frequency Assignment Audit Log')).toBeVisible();
    // Wait for data to load
    await expect(page.getByText('Alpha 1').first()).toBeVisible({ timeout: 8000 });

    const filterInput = page.getByPlaceholder('Filter by unit name...');
    await filterInput.fill('Alpha');
    await expect(page.getByText('Alpha 1').first()).toBeVisible({ timeout: 5000 });

    await filterInput.fill('NonExistentUnit');
    await expect(page.getByText('No audit log entries found.')).toBeVisible({ timeout: 5000 });
  });

  test('TC-ML-5: Export CSV button enabled when entries exist', async ({ page }) => {
    await seedAuth(page, token);
    await page.goto(`${BASE}/events/${eventId}/audit-log`);
    await expect(page.getByText('Frequency Assignment Audit Log')).toBeVisible();
    // Wait for entries to load
    await expect(page.getByText('Alpha 1').first()).toBeVisible({ timeout: 8000 });
    const exportBtn = page.getByRole('button', { name: /export csv/i });
    await expect(exportBtn).toBeVisible();
    await expect(exportBtn).toBeEnabled();
  });

  test('TC-ML-6: Back navigation returns to previous page', async ({ page }) => {
    await seedAuth(page, token);
    await page.goto(`${BASE}/events/${eventId}`);
    await page.goto(`${BASE}/events/${eventId}/audit-log`);
    await expect(page.getByText('Frequency Assignment Audit Log')).toBeVisible();
    await page.getByRole('button', { name: /back/i }).click();
    await expect(page).not.toHaveURL(new RegExp(`/events/${eventId}/audit-log`));
  });
});

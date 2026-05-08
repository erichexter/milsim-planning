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
    data: { name: `E2E Radio Test ${Date.now()}` },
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

test.describe('Radio Channels — PR #926 E2E', () => {
  let token: string;
  let eventId: string;
  let squadId: string;

  test.beforeAll(async () => {
    token = await getCommanderToken();
    const setup = await setupEvent(token);
    eventId = setup.eventId;
    squadId = setup.squadId;
  });

  test('TC-RC-1: Radio channels page loads with empty state', async ({ page }) => {
    await seedAuth(page, token);
    await page.goto(`${BASE}/events/${eventId}/radio-channels`);
    await expect(page.getByRole('heading', { name: 'Radio Channels' })).toBeVisible();
    await expect(page.getByText('No radio channels yet.')).toBeVisible();
    await expect(page.getByRole('heading', { name: 'Frequency Assignments' })).toBeVisible();
  });

  test('TC-RC-2: Created channel appears in channel list', async ({ page, request }) => {
    await request.post(`${API}/api/events/${eventId}/radio-channels`, {
      headers: { Authorization: `Bearer ${token}` },
      data: { name: 'Command Net', scope: 'VHF' },
    });

    await seedAuth(page, token);
    await page.goto(`${BASE}/events/${eventId}/radio-channels`);
    await expect(page.getByRole('heading', { name: 'Radio Channels' })).toBeVisible();
    await expect(page.getByText('Command Net')).toBeVisible({ timeout: 8000 });
    await expect(page.getByText('VHF').first()).toBeVisible();
  });

  test('TC-RC-3: Frequency assignment appears after creation', async ({ page, request }) => {
    const chanRes = await request.post(`${API}/api/events/${eventId}/radio-channels`, {
      headers: { Authorization: `Bearer ${token}` },
      data: { name: 'Bravo Net', scope: 'VHF' },
    });
    const chan = await chanRes.json();

    const assignRes = await request.post(`${API}/api/events/${eventId}/channel-assignments`, {
      headers: { Authorization: `Bearer ${token}` },
      data: {
        radioChannelId: chan.id,
        squadId: squadId,
        primaryFrequency: 36.500,
        overrideConflict: false,
      },
    });
    expect(assignRes.status()).toBe(201);

    await seedAuth(page, token);
    await page.goto(`${BASE}/events/${eventId}/radio-channels`);
    await expect(page.getByRole('heading', { name: 'Frequency Assignments' })).toBeVisible();
    await expect(page.getByText('Alpha 1').first()).toBeVisible({ timeout: 8000 });
  });

  test('TC-RC-4: Export button present when assignments exist', async ({ page, request }) => {
    const chanRes = await request.post(`${API}/api/events/${eventId}/radio-channels`, {
      headers: { Authorization: `Bearer ${token}` },
      data: { name: 'Export Test Net', scope: 'VHF' },
    });
    const chan = await chanRes.json();
    await request.post(`${API}/api/events/${eventId}/channel-assignments`, {
      headers: { Authorization: `Bearer ${token}` },
      data: {
        radioChannelId: chan.id,
        squadId: squadId,
        primaryFrequency: 45.025,
        overrideConflict: false,
      },
    });

    await seedAuth(page, token);
    await page.goto(`${BASE}/events/${eventId}/radio-channels`);
    await expect(page.getByRole('heading', { name: 'Radio Channels' })).toBeVisible();
    await expect(page.getByText('Alpha 1').first()).toBeVisible({ timeout: 8000 });
    const exportBtn = page.getByRole('button', { name: "Export frequency mapping" });
    await expect(exportBtn).toBeVisible();
    await expect(exportBtn).toBeEnabled();
  });

  test('TC-RC-5: Breadcrumb navigates back to event page', async ({ page }) => {
    await seedAuth(page, token);
    await page.goto(`${BASE}/events/${eventId}/radio-channels`);
    await expect(page.getByRole('heading', { name: 'Radio Channels' })).toBeVisible();
    await page.getByRole('link', { name: 'Event', exact: true }).click();
    await expect(page).toHaveURL(new RegExp(`/events/${eventId}$`));
  });
});

import { chromium } from '@playwright/test';
import * as fs from 'fs';

const FRONTEND = 'http://localhost:5173';
const API = 'http://localhost:5000';
const SCREENSHOT_DIR = '/home/eric/projects/milsim-planning/wiki/screenshots/ux-walkthrough';

async function login(): Promise<string> {
  const resp = await fetch(`${API}/api/auth/login`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ email: 'commander@dev.local', password: 'DevPass123!' }),
  });
  const body = await resp.json() as { token: string };
  return body.token;
}

async function apiPost<T = Record<string, unknown>>(token: string, path: string, data: object): Promise<T> {
  const resp = await fetch(`${API}${path}`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', 'Authorization': `Bearer ${token}` },
    body: JSON.stringify(data),
  });
  const text = await resp.text();
  if (!resp.ok) throw new Error(`POST ${path} -> ${resp.status}: ${text}`);
  return JSON.parse(text) as T;
}

async function apiPatch(token: string, path: string, data: object): Promise<void> {
  await fetch(`${API}${path}`, {
    method: 'PATCH',
    headers: { 'Content-Type': 'application/json', 'Authorization': `Bearer ${token}` },
    body: JSON.stringify(data),
  });
}

// eslint-disable-next-line @typescript-eslint/no-explicit-any
async function seedAuth(page: any, token: string) {
  return page.evaluate((t: string) => {
    localStorage.setItem('milsim_token', t);
  }, token);
}

(async () => {
  fs.mkdirSync(SCREENSHOT_DIR, { recursive: true });

  // ── 1. Seed data ──────────────────────────────────────────────────────────

  const token = await login();
  console.log('Logged in');

  // Create event
  const event = await apiPost<{ id: string; name: string }>(token, '/api/events', {
    name: 'Operation Iron Thunder',
    location: 'Ft. Bragg Training Area 7',
    startDate: '2026-07-12',
    endDate: '2026-07-13',
    description: 'Joint force training exercise. Alpha and Bravo factions contest grid 447-882. Objectives: establish comms dominance, secure firebase positions.',
  });
  const eventId = event.id;
  console.log('Created event:', eventId);

  // Alpha faction platoon + squads
  const alphaPlatoon = await apiPost<{ id: string }>(token, `/api/events/${eventId}/platoons`, {
    name: 'Alpha Platoon', order: 1,
  });
  const alphaSquad1 = await apiPost<{ id: string }>(token, `/api/platoons/${alphaPlatoon.id}/squads`, {
    name: 'Alpha 1', order: 1,
  });
  const alphaSquad2 = await apiPost<{ id: string }>(token, `/api/platoons/${alphaPlatoon.id}/squads`, {
    name: 'Alpha 2', order: 2,
  });

  // Bravo faction platoon + squads
  const bravoPlatoon = await apiPost<{ id: string }>(token, `/api/events/${eventId}/platoons`, {
    name: 'Bravo Platoon', order: 2,
  });
  const bravoSquad1 = await apiPost<{ id: string }>(token, `/api/platoons/${bravoPlatoon.id}/squads`, {
    name: 'Bravo 1', order: 1,
  });
  const bravoSquad2 = await apiPost<{ id: string }>(token, `/api/platoons/${bravoPlatoon.id}/squads`, {
    name: 'Bravo 2', order: 2,
  });
  console.log('Factions and units seeded');

  // Radio channels
  const cmdNet = await apiPost<{ id: string }>(token, `/api/events/${eventId}/radio-channels`, {
    name: 'Command Net', scope: 'VHF',
  });
  const fireNet = await apiPost<{ id: string }>(token, `/api/events/${eventId}/radio-channels`, {
    name: 'Fire Support Net', scope: 'VHF',
  });
  const logNet = await apiPost<{ id: string }>(token, `/api/events/${eventId}/radio-channels`, {
    name: 'Logistics Net', scope: 'UHF',
  });

  // Update channels with descriptions
  await apiPatch(token, `/api/radio-channels/${cmdNet.id}`, {
    name: 'Command Net', scope: 'VHF', description: 'All-element command coordination',
  });
  await apiPatch(token, `/api/radio-channels/${fireNet.id}`, {
    name: 'Fire Support Net', scope: 'VHF', description: 'Artillery and air coordination',
  });
  console.log('Radio channels seeded');

  // Frequency assignments (Alpha 1 → Command Net @ 36.500)
  await apiPost(token, `/api/events/${eventId}/channel-assignments`, {
    radioChannelId: cmdNet.id, squadId: alphaSquad1.id,
    primaryFrequency: 36.500, overrideConflict: false,
  });
  // Alpha 2 → Fire Support Net @ 38.250
  await apiPost(token, `/api/events/${eventId}/channel-assignments`, {
    radioChannelId: fireNet.id, squadId: alphaSquad2.id,
    primaryFrequency: 38.250, overrideConflict: false,
  });
  // Bravo 1 → Command Net @ 36.500 (same as Alpha 1 — conflict!)
  await apiPost(token, `/api/events/${eventId}/channel-assignments`, {
    radioChannelId: cmdNet.id, squadId: bravoSquad1.id,
    primaryFrequency: 36.500, overrideConflict: true, // override to create conflict
  });
  // Bravo 2 → Logistics Net @ 225.100
  await apiPost(token, `/api/events/${eventId}/channel-assignments`, {
    radioChannelId: logNet.id, squadId: bravoSquad2.id,
    primaryFrequency: 225.100, overrideConflict: false,
  });
  console.log('Frequency assignments seeded (including one conflict)');

  // ── 2. Screenshots ────────────────────────────────────────────────────────

  const browser = await chromium.launch({ headless: true });

  // ── FLOW 1: Login page (unauthenticated) ──────────────────────────────────
  const anonCtx = await browser.newContext({ viewport: { width: 1280, height: 800 } });
  const anonPage = await anonCtx.newPage();
  await anonPage.goto(`${FRONTEND}/auth/login`);
  await anonPage.waitForSelector('form', { timeout: 10000 });
  await anonPage.screenshot({ path: `${SCREENSHOT_DIR}/01-login-page.png` });
  console.log('01: Login page');
  await anonPage.close();
  await anonCtx.close();

  // Authenticated context
  const ctx = await browser.newContext({ viewport: { width: 1280, height: 800 } });
  const page = await ctx.newPage();
  await page.goto(FRONTEND);
  await seedAuth(page, token);

  // ── FLOW 2: Dashboard ─────────────────────────────────────────────────────
  await page.goto(`${FRONTEND}/dashboard`);
  await page.waitForSelector('h1', { timeout: 10000 });
  await page.screenshot({ path: `${SCREENSHOT_DIR}/02-dashboard.png` });
  console.log('02: Dashboard');

  // ── FLOW 3: Event list ────────────────────────────────────────────────────
  await page.goto(`${FRONTEND}/events`);
  await page.waitForSelector('h1', { timeout: 10000 });
  await page.waitForTimeout(1500); // let event card render
  await page.screenshot({ path: `${SCREENSHOT_DIR}/03-event-list.png` });
  console.log('03: Event list');

  // ── FLOW 4: Event detail ──────────────────────────────────────────────────
  await page.goto(`${FRONTEND}/events/${eventId}`);
  await page.waitForSelector('h1, h2', { timeout: 10000 });
  await page.waitForTimeout(1500);
  await page.screenshot({ path: `${SCREENSHOT_DIR}/04-event-detail.png` });
  console.log('04: Event detail');

  // ── FLOW 5: Hierarchy builder (factions & units) ──────────────────────────
  await page.goto(`${FRONTEND}/events/${eventId}/hierarchy`);
  await page.waitForSelector('h1, h2, .card', { timeout: 10000 });
  await page.waitForTimeout(1500);
  await page.screenshot({ path: `${SCREENSHOT_DIR}/05-hierarchy-builder.png` });
  console.log('05: Hierarchy builder');

  // ── FLOW 6: Roster view ───────────────────────────────────────────────────
  await page.goto(`${FRONTEND}/events/${eventId}/roster`);
  await page.waitForSelector('h1, h2, table, .card', { timeout: 10000 });
  await page.waitForTimeout(1000);
  await page.screenshot({ path: `${SCREENSHOT_DIR}/06-roster-view.png` });
  console.log('06: Roster view');

  // ── FLOW 7: Radio channels page (channels + assignments) ──────────────────
  await page.goto(`${FRONTEND}/events/${eventId}/radio-channels`);
  await page.waitForSelector('h1, h2', { timeout: 10000 });
  await page.waitForTimeout(2000); // let all data load
  await page.screenshot({ path: `${SCREENSHOT_DIR}/07-radio-channels.png` });
  console.log('07: Radio channels page');

  // ── FLOW 8: Scroll down to assignments panel ──────────────────────────────
  await page.evaluate(() => window.scrollTo(0, document.body.scrollHeight));
  await page.waitForTimeout(500);
  await page.screenshot({ path: `${SCREENSHOT_DIR}/08-frequency-assignments.png` });
  console.log('08: Frequency assignments panel');

  // Scroll back to top for next actions
  await page.evaluate(() => window.scrollTo(0, 0));

  // ── FLOW 9: Add channel button (show dialog) ──────────────────────────────
  const addBtn = page.getByRole('button', { name: /add channel/i });
  if (await addBtn.isVisible()) {
    await addBtn.click();
    await page.waitForTimeout(800);
    await page.screenshot({ path: `${SCREENSHOT_DIR}/09-add-channel-dialog.png` });
    console.log('09: Add channel dialog');
    // Close dialog
    await page.keyboard.press('Escape');
    await page.waitForTimeout(500);
  } else {
    // Fallback: take shot of the page as-is (channel form might be inline)
    await page.screenshot({ path: `${SCREENSHOT_DIR}/09-add-channel-dialog.png` });
    console.log('09: Add channel (form state)');
  }

  // ── FLOW 10: Conflict detection — scroll to conflict indicator ───────────
  await page.goto(`${FRONTEND}/events/${eventId}/radio-channels`);
  await page.waitForTimeout(2500);
  // Look for any conflict / alert / warning indicator
  const conflictEl = page.locator('[class*="conflict"], [class*="warning"], [class*="alert"], [aria-label*="conflict"]').first();
  if (await conflictEl.isVisible({ timeout: 3000 })) {
    await conflictEl.scrollIntoViewIfNeeded();
    await page.waitForTimeout(500);
  }
  await page.screenshot({ path: `${SCREENSHOT_DIR}/10-conflict-detection.png` });
  console.log('10: Conflict detection');

  // ── FLOW 11: Frequency audit log (History panel) ───────────────────────────
  // The FrequencyAuditLog component is embedded in the radio channels page
  const historyBtn = page.getByRole('button', { name: /history|audit|log/i });
  if (await historyBtn.isVisible({ timeout: 3000 })) {
    await historyBtn.click();
    await page.waitForTimeout(1000);
  } else {
    // Try clicking History icon (Lucide <History /> button)
    const historyIcon = page.locator('button[aria-label*="history"], button:has(svg)').last();
    if (await historyIcon.isVisible({ timeout: 2000 })) {
      await historyIcon.click();
      await page.waitForTimeout(1000);
    }
  }
  await page.screenshot({ path: `${SCREENSHOT_DIR}/11-audit-log.png` });
  console.log('11: Frequency audit log');

  // ── FLOW 12: Export CSV button (visible on radio channels page) ───────────
  await page.goto(`${FRONTEND}/events/${eventId}/radio-channels`);
  await page.waitForTimeout(2000);
  // Scroll to export area
  const exportBtn = page.getByRole('link', { name: /export|csv/i }).or(page.getByRole('button', { name: /export|csv/i }));
  if (await exportBtn.isVisible({ timeout: 3000 })) {
    await exportBtn.scrollIntoViewIfNeeded();
    await page.waitForTimeout(300);
  }
  await page.screenshot({ path: `${SCREENSHOT_DIR}/12-export-csv.png` });
  console.log('12: Export CSV');

  await browser.close();

  const shots = fs.readdirSync(SCREENSHOT_DIR).filter(f => f.endsWith('.png'));
  console.log(`\nDone — ${shots.length} screenshots in ${SCREENSHOT_DIR}`);
  shots.forEach(f => console.log(' ', f));
})();

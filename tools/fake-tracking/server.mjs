// A stand-in for BLUFOR Tracking, for local development and the Playwright smoke test ONLY.
// It speaks the few Tracking routes Planning uses, with the same shapes:
//   POST /auth/enter            sign in or create (TR/AuthEnter.cs)
//   POST /auth/refresh          rotate the refresh token (Identity bearer)
//   GET  /me                    who am I (T0)
//   POST /auth/password-reset/request|confirm
//   DELETE /auth/account        "Not you? Undo"
//   GET  /meta
//   GET  /airsoft/…             a tiny page standing in for Tracking web (reads the same fc_token)
// In-memory, no dependencies, never for production. Accounts match Planning's DevSeed ids.
import { createServer } from 'node:http'
import { randomBytes, randomUUID } from 'node:crypto'
import { readFileSync } from 'node:fs'
import { gameMembers } from './game.mjs'

const PORT = Number(process.env.PORT ?? 7199)
const ACCESS_SECONDS = Number(process.env.ACCESS_SECONDS ?? 3600)
const UNDO_WINDOW_MS = 10 * 60 * 1000

const users = new Map() // email -> { id, email, password, createdAt, failures, lockedUntil }
const access = new Map() // token -> { userId, expiresAt }
const refresh = new Map() // token -> userId
const apiTokens = new Map() // bft_ token -> { userId, id, name, scope }

function addUser(id, email, password, createdAt = Date.now() - 90 * 864e5) {
  users.set(email, { id, email, password, createdAt, failures: 0, lockedUntil: 0 })
}
/* THE ONE FIXTURE (#985). These accounts are not written here any more: this file, the API seed
 * and the Playwright specs all read fixtures/raven.json, so a changed password cannot leave the
 * three disagreeing -- which used to surface as a sign-in test failing for no visible reason. */
const FIXTURE = JSON.parse(readFileSync(new URL('./fixtures/raven.json', import.meta.url), 'utf8'))
if (!Array.isArray(FIXTURE.accounts) || FIXTURE.accounts.length === 0) {
  throw new Error('fixtures/raven.json has no accounts; the fake Tracking would start with nobody able to sign in')
}
for (const a of FIXTURE.accounts) addUser(a.id, a.email, a.password)
// A fixed API token for BARON, so the MCP server can be tried locally.
apiTokens.set('bft_dev_baron_claude', { userId: '11111111-1111-4111-8111-111111111111', id: randomUUID(), name: 'Claude (dev)', scope: 'write' })

const byId = (id) => [...users.values()].find((u) => u.id === id)

function issue(user) {
  const accessToken = 'fca_' + randomBytes(24).toString('base64url')
  const refreshToken = 'fcr_' + randomBytes(24).toString('base64url')
  access.set(accessToken, { userId: user.id, expiresAt: Date.now() + ACCESS_SECONDS * 1000 })
  refresh.set(refreshToken, user.id)
  return { tokenType: 'Bearer', accessToken, expiresIn: ACCESS_SECONDS, refreshToken }
}

function caller(req) {
  const h = req.headers.authorization ?? ''
  if (!h.startsWith('Bearer ')) return null
  const t = h.slice(7)
  if (apiTokens.has(t)) {
    const a = apiTokens.get(t)
    const u = byId(a.userId)
    return u ? { user: u, token: a } : null
  }
  const s = access.get(t)
  if (!s || s.expiresAt < Date.now()) return null
  const u = byId(s.userId)
  return u ? { user: u, token: null } : null
}

const json = (res, status, body) => {
  res.writeHead(status, { 'Content-Type': 'application/json', 'Cache-Control': 'no-store' })
  res.end(JSON.stringify(body))
}

async function body(req) {
  let raw = ''
  for await (const c of req) raw += c
  try {
    return JSON.parse(raw || '{}')
  } catch {
    return {}
  }
}

const trackingPage = readFileSync(new URL('./tracking.html', import.meta.url))
const trackingJs = readFileSync(new URL('./tracking.js', import.meta.url))

createServer(async (req, res) => {
  const url = new URL(req.url, 'http://x')
  const path = url.pathname.replace(/\/+$/, '') || '/'

  if (req.method === 'GET' && (path === '/airsoft' || path === '/airsoft/index.html')) {
    res.writeHead(200, { 'Content-Type': 'text/html', 'Content-Security-Policy': "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:" })
    return res.end(trackingPage)
  }
  if (req.method === 'GET' && path === '/airsoft/tracking.js') {
    res.writeHead(200, { 'Content-Type': 'text/javascript' })
    return res.end(trackingJs)
  }
  if (req.method === 'GET' && path === '/meta') return json(res, 200, { apiVersion: '1.0.3', features: ['auth.enter', 'me'] })

  if (req.method === 'POST' && path === '/auth/enter') {
    const { email, password } = await body(req)
    const e = String(email ?? '').trim().toLowerCase()
    if (!e || !password) return json(res, 400, { error: 'Email and password are required.', reason: 'missingCredentials' })
    if (!/^[^@\s]+@[^@\s]+\.[^@\s]+$/.test(e)) return json(res, 400, { error: 'That does not look like an email address.', reason: 'invalidEmail' })
    let u = users.get(e)
    let created = false
    if (!u) {
      if (String(password).length < 10) return json(res, 400, { error: 'Choose a longer password (at least 10 characters).', reason: 'invalidPassword' })
      addUser(randomUUID(), e, password, Date.now())
      u = users.get(e)
      created = true
    }
    if (u.lockedUntil > Date.now()) return json(res, 401, { error: 'Too many wrong passwords.', reason: 'lockedOut', created })
    if (u.password !== password) {
      u.failures += 1
      if (u.failures >= 5) {
        u.failures = 0
        u.lockedUntil = Date.now() + 5 * 60 * 1000
        return json(res, 401, { error: 'Too many wrong passwords.', reason: 'lockedOut', created })
      }
      return json(res, 401, { error: 'This email has a BLUFOR account, and that password did not match.', reason: 'wrongPassword', created })
    }
    u.failures = 0
    return json(res, 200, { created, ...issue(u) })
  }

  if (req.method === 'POST' && path === '/auth/refresh') {
    const { refreshToken } = await body(req)
    const userId = refresh.get(refreshToken)
    if (!userId) return json(res, 401, {})
    refresh.delete(refreshToken)
    const u = byId(userId)
    return u ? json(res, 200, issue(u)) : json(res, 401, {})
  }

  if (req.method === 'GET' && path === '/me') {
    const c = caller(req)
    if (!c) return json(res, 401, {})
    return json(res, 200, {
      userId: c.user.id,
      email: c.user.email,
      emailConfirmed: false,
      via: c.token ? 'apiToken' : 'session',
      token: c.token ? { id: c.token.id, name: c.token.name, scope: c.token.scope } : null,
    })
  }

  if (req.method === 'POST' && path === '/auth/password-reset/request') return json(res, 200, { sent: true })
  if (req.method === 'POST' && path === '/auth/password-reset/confirm') {
    const { email, code, newPassword } = await body(req)
    const u = users.get(String(email ?? '').trim().toLowerCase())
    if (!u || code !== '123456') return json(res, 400, { error: 'That code is not right.', reason: 'badCode' })
    u.password = newPassword
    return json(res, 200, { reset: true })
  }

  if (req.method === 'DELETE' && path === '/auth/account') {
    const c = caller(req)
    if (!c || c.token) return json(res, 401, {})
    users.delete(c.user.email)
    return json(res, 200, { deleted: true, undone: Date.now() - c.user.createdAt < UNDO_WINDOW_MS })
  }

  /* G05 (#1207): the one game the dev seed's game-day route points at (DevGameDayController.EventId). Tracking
   * has two squad leaders signed in and one not, so the game-day board shows a covered squad and an uncovered one.
   * A caller must hold a token, as the real Tracking requires. */
  const GAME = 'e5e5e5e5-0000-4000-8000-00000000a105'
  if (req.method === 'GET' && path === `/events/${GAME}`) {
    if (!caller(req)) return json(res, 401, {})
    return json(res, 200, {
      id: GAME, wireId: 1, name: 'OP: DEV GAME DAY', location: null, startsAt: new Date().toISOString(), state: 'Live',
      session: { index: 0, count: 1, clockRunning: false },
      members: gameMembers(),
      boundary: null,
      grid: { mode: 'Off', cellMeters: 1000, originLatE7: null, originLonE7: null, labelPlacement: 'Center', labelSize: 'Medium', lineWidthPx: 1, lineOpacityPct: 50, lineColor: '#ffffff' },
      basemap: null,
    })
  }
  /* The field-move read (#1219): Planning's send review asks Tracking who is in which unit now. Without this route
   * the read answered 404, the review had nothing to compare, and G06 could not show its amber row. */
  if (req.method === 'GET' && path === `/events/${GAME}/roster`) return caller(req) ? json(res, 200, gameMembers()) : json(res, 401, {})
  /* The unit list (#1309). Planning builds each member's unit label from the unit id and this list before it compares
   * (TrackingUnitLabels.ReadRosterAsync). Without the route that read answered 404, the review said "Tracking did not
   * answer", and G06 lost its amber row again. The fake's members carry their unit as text and no unit id, so an empty
   * list leaves that text as it is. */
  if (req.method === 'GET' && path === `/events/${GAME}/units`) return caller(req) ? json(res, 200, []) : json(res, 401, {})
  if (req.method === 'GET' && path === `/events/${GAME}/join-codes`) return caller(req) ? json(res, 200, []) : json(res, 401, {})

  json(res, 404, { error: 'Not found' })
}).listen(PORT, () => console.log(`fake BLUFOR Tracking on :${PORT}`))

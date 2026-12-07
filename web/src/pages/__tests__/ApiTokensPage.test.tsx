import { describe, expect, it, vi, beforeEach } from 'vitest'
import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { ACCOUNT, json, renderAt, routeFetch } from '@/test/render'
import { saveTokens } from '@/lib/session'

const TOKEN = {
  id: 't1',
  name: 'Claude on my laptop',
  scope: 'write',
  hint: 'bpt_k3Xa',
  createdAt: '2026-12-01T12:00:00Z',
  expiresAt: '2027-03-01T12:00:00Z',
  lastUsedAt: null,
}

const SECRET = 'bpt_k3XaVeryLongRandomPartThatIsOnlyShownOnce0123456789'

beforeEach(() => {
  vi.restoreAllMocks()
  saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
})

const mount = (list: object[], extra: Record<string, (init?: RequestInit) => Response> = {}) => {
  vi.spyOn(globalThis, 'fetch').mockImplementation(
    routeFetch({
      'GET /plan/api/account': () => json(ACCOUNT),
      'GET /plan/api/account/tokens': () => json(list),
      ...extra,
    }),
  )
  renderAt('/settings/tokens')
}

describe('Settings, API tokens (#1015)', () => {
  it('lists each token with its access and when it was used, never the token', async () => {
    mount([TOKEN, { ...TOKEN, id: 't2', name: 'ChatGPT', scope: 'read', hint: 'bpt_Q9zz', lastUsedAt: '2026-12-05T09:00:00Z' }])

    const rows = await screen.findByTestId('token-rows')
    // The count is asserted, because a list that renders nothing passes every check inside it.
    expect(within(rows).getAllByRole('listitem')).toHaveLength(2)
    expect(within(rows).getByText('Claude on my laptop')).toBeInTheDocument()
    expect(within(rows).getByText('Write')).toBeInTheDocument()
    expect(within(rows).getByText('Read')).toBeInTheDocument()
    expect(within(rows).getByText(/never used/)).toBeInTheDocument()
    expect(within(rows).getByText(/last used Dec 5, 2026/)).toBeInTheDocument()
  })

  it('says so when there are no tokens', async () => {
    mount([])
    expect(await screen.findByText(/No tokens yet/)).toBeInTheDocument()
  })

  it('shows a new token once, with the server address, and sends the chosen access', async () => {
    let sent: unknown = null
    mount([], {
      'POST /plan/api/account/tokens': (init) => {
        sent = JSON.parse(String(init?.body))
        return json({ details: { ...TOKEN, scope: 'read' }, token: SECRET }, 201)
      },
    })

    // Read is the default: least privilege unless the person picks more.
    expect(await screen.findByLabelText(/Read/)).toBeChecked()
    await userEvent.type(screen.getByLabelText(/Name/), 'Claude on my laptop')
    await userEvent.click(screen.getByRole('button', { name: 'Create token' }))

    const made = await screen.findByTestId('token-made')
    expect(within(made).getByLabelText('Your new token')).toHaveValue(SECRET)
    expect(within(made).getByText('Copy it now. You will not see it again.')).toBeInTheDocument()
    expect(within(made).getByText(/\/plan\/mcp$/)).toBeInTheDocument()
    expect(sent).toEqual({ name: 'Claude on my laptop', scope: 'read' })

    // Done hides it, and nothing on the page can bring it back.
    await userEvent.click(within(made).getByRole('button', { name: 'Done' }))
    expect(screen.queryByTestId('token-made')).not.toBeInTheDocument()
    expect(document.body.innerHTML).not.toContain(SECRET)
  })

  it('asks before it revokes, then revokes', async () => {
    let revoked = false
    mount([TOKEN], {
      'DELETE /plan/api/account/tokens/t1': () => {
        revoked = true
        return new Response(null, { status: 204 })
      },
    })

    await userEvent.click(await screen.findByRole('button', { name: 'Revoke Claude on my laptop' }))
    expect(revoked).toBe(false)
    expect(screen.getByText('Revoke it? The assistant stops at once.')).toBeInTheDocument()

    await userEvent.click(screen.getByRole('button', { name: 'Revoke' }))
    await vi.waitFor(() => expect(revoked).toBe(true))
  })

  it('shows the refusal when the token was not made', async () => {
    mount([], {
      'POST /plan/api/account/tokens': () =>
        json({ error: 'You have 20 tokens. Revoke one you no longer use first.', reason: 'tooManyTokens' }, 409),
    })
    await userEvent.type(await screen.findByLabelText(/Name/), 'one more')
    await userEvent.click(screen.getByRole('button', { name: 'Create token' }))
    expect(await screen.findByText(/Revoke one you no longer use first/)).toBeInTheDocument()
  })
})

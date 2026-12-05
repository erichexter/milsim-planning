import { render } from '@testing-library/react'
import { createMemoryRouter, RouterProvider } from 'react-router'
import { QueryClientProvider } from '@tanstack/react-query'
import { makeQueryClient, routes } from '@/routes'

/** Renders the real route table at `path`, like the browser does under /plan. */
export function renderAt(path: string) {
  const router = createMemoryRouter(routes, { initialEntries: [path] })
  const client = makeQueryClient()
  const utils = render(
    <QueryClientProvider client={client}>
      <RouterProvider router={router} />
    </QueryClientProvider>,
  )
  return { ...utils, router, client }
}

export const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

export const ACCOUNT = {
  id: '11111111-1111-4111-8111-111111111111',
  email: 'ctan@example.com',
  displayName: 'Chris Tan',
  emailConfirmed: true,
  emailConfirmedAt: '2026-12-01T00:00:00Z',
  createdAt: '2026-04-01T00:00:00Z',
  via: 'web',
}

/** A fetch stub that answers by URL; unknown URLs fail the test loudly. */
export function routeFetch(table: Record<string, (init?: RequestInit) => Response | Promise<Response>>) {
  return async (input: RequestInfo | URL, init?: RequestInit) => {
    const url = typeof input === 'string' ? input : input instanceof URL ? input.pathname : input.url
    const key = `${(init?.method ?? 'GET').toUpperCase()} ${url}`
    const handler = table[key]
    if (!handler) throw new Error(`Unexpected fetch: ${key}`)
    return handler(init)
  }
}

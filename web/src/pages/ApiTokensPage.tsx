import { useState, type FormEvent } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Check, Copy, KeyRound } from 'lucide-react'
import { Button, Card, Chip, Field, Input, Note } from '@/components/ui'
import { SettingsNav } from '@/components/SettingsNav'
import { useOnline } from '@/hooks/useOnline'
import { ApiError, NetworkError, del, get, post, type AccessToken, type AccessTokenMade } from '@/lib/api'
import { cn } from '@/lib/utils'
import { LoadError } from './MyPlansPage'

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec']

/** "Dec 6, 2026", in the reader's own time zone: these are instants, not calendar days. */
function day(iso: string): string {
  const d = new Date(iso)
  return `${MONTHS[d.getMonth()]} ${d.getDate()}, ${d.getFullYear()}`
}

function errorText(err: unknown, fallback: string) {
  return err instanceof ApiError || err instanceof NetworkError ? err.message : fallback
}

/** The address an assistant connects to. Same origin as this page, so it is right on every host. */
const mcpUrl = () => `${window.location.origin}/plan/mcp`

/**
 * Settings › API tokens (#1015). There is no board for this screen; it follows the DS2 controls.
 *
 * A token lets an AI assistant act as this person at /plan/mcp, and nowhere else. The page makes
 * three promises and keeps them in the copy: the token is shown once, it can be revoked at any
 * time with effect on the very next call, and it can never do more than the person can.
 */
export function ApiTokensPage() {
  const queryClient = useQueryClient()
  const online = useOnline()
  const tokens = useQuery({ queryKey: ['account', 'tokens'], queryFn: () => get<AccessToken[]>('account/tokens') })

  const [name, setName] = useState('')
  const [scope, setScope] = useState<'read' | 'write'>('read')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [made, setMade] = useState<AccessTokenMade | null>(null)
  const [copied, setCopied] = useState(false)

  async function create(e: FormEvent) {
    e.preventDefault()
    setBusy(true)
    setError(null)
    try {
      const reply = await post<AccessTokenMade>('account/tokens', { name, scope })
      setMade(reply)
      setCopied(false)
      setName('')
      setScope('read')
      await queryClient.invalidateQueries({ queryKey: ['account', 'tokens'] })
    } catch (err) {
      setError(errorText(err, 'The token was not made.'))
    } finally {
      setBusy(false)
    }
  }

  async function copy() {
    if (!made) return
    try {
      await navigator.clipboard.writeText(made.token)
      setCopied(true)
    } catch {
      // A browser that refuses the clipboard still shows the token to select by hand.
    }
  }

  return (
    <div className="md:flex">
      <SettingsNav />
      <main className="w-full max-w-[720px] px-4 pb-16 pt-6 md:px-12 md:pt-9" data-testid="api-tokens">
        <h1 className="m-0 text-[28px] font-bold">API tokens</h1>
        <p className="mb-0 mt-2 text-[15px] text-muted">
          Let an AI assistant, such as Claude or ChatGPT, set up your plans for you. A token acts as you. It sees only
          the plans you can see, and it can do only what you can do.
        </p>

        {made && (
          <Card className="mt-6 border-ok p-6" data-testid="token-made">
            <div className="flex items-center gap-2 text-[17px] font-semibold">
              <KeyRound size={18} aria-hidden className="text-ok" /> {made.details.name} is ready
            </div>
            <p className="mb-3 mt-1 text-[14px] text-muted">Copy it now. You will not see it again.</p>
            <div className="flex gap-2">
              <Input aria-label="Your new token" value={made.token} readOnly mono className="min-w-0 flex-1 text-[13px]" onFocus={(e) => e.currentTarget.select()} />
              <Button type="button" variant="ghost" onClick={copy}>
                {copied ? <Check size={16} aria-hidden /> : <Copy size={16} aria-hidden />} {copied ? 'Copied' : 'Copy'}
              </Button>
            </div>
            <div className="mt-4 text-[13.5px] leading-relaxed text-muted">
              In your assistant, add a connector with this server address:
              <code className="mt-1 block break-all rounded-[8px] border border-line bg-ink px-3 py-2 text-[13px] text-fg">{mcpUrl()}</code>
              and send the token as <code className="text-fg">Authorization: Bearer</code>.
            </div>
            <Button type="button" variant="ghost" className="mt-4" onClick={() => setMade(null)}>
              Done
            </Button>
          </Card>
        )}

        <Card className="mt-6 p-6">
          <h2 className="m-0 text-[17px] font-semibold">New token</h2>
          <form onSubmit={create} className="mt-4 flex flex-col gap-5">
            <Field label="Name" htmlFor="token-name" required hint="So you can tell your tokens apart, for example “Claude on my laptop”.">
              <Input id="token-name" value={name} maxLength={60} onChange={(e) => setName(e.target.value)} />
            </Field>
            <fieldset className="m-0 flex flex-col gap-2 border-0 p-0">
              <legend className="mb-1.5 text-[13px] font-medium text-fg/90">Access</legend>
              <ScopeChoice value="read" current={scope} onChange={setScope} title="Read" text="Look only. It cannot change anything." />
              <ScopeChoice
                value="write"
                current={scope}
                onChange={setScope}
                title="Write"
                text="Make changes to your plans. It asks you first before it emails anyone or changes who has access."
              />
            </fieldset>
            {error && <Note tone="error">{error}</Note>}
            <div className="flex flex-wrap items-center gap-4">
              <Button type="submit" disabled={busy || !online || name.trim().length === 0}>
                {busy ? 'Making…' : 'Create token'}
              </Button>
              {!online && <span className="text-[13.5px] text-warn">You are offline. Reconnect to make a token.</span>}
            </div>
          </form>
        </Card>

        <h2 className="mb-0 mt-8 text-[17px] font-semibold">Your tokens</h2>
        {tokens.isError && <LoadError error={tokens.error} onRetry={() => tokens.refetch()} what="Your tokens did not load" />}
        {tokens.isPending && <div className="skeleton mt-3 h-24 w-full rounded-[12px]" aria-label="Loading your tokens" />}
        {tokens.data && tokens.data.length === 0 && (
          <p className="mt-2 text-[14px] text-muted">No tokens yet. No assistant can act as you.</p>
        )}
        {tokens.data && tokens.data.length > 0 && (
          <ul className="m-0 mt-3 flex list-none flex-col gap-3 p-0" data-testid="token-rows">
            {tokens.data.map((t) => (
              <TokenRow key={t.id} token={t} online={online} />
            ))}
          </ul>
        )}
        <p className="mt-6 text-[13px] text-muted">
          A token stops working 90 days after you make it. Revoke one at any time and the assistant loses access at once.
        </p>
      </main>
    </div>
  )
}

function ScopeChoice({ value, current, onChange, title, text }: {
  value: 'read' | 'write'
  current: 'read' | 'write'
  onChange: (v: 'read' | 'write') => void
  title: string
  text: string
}) {
  const id = `scope-${value}`
  return (
    <label
      htmlFor={id}
      className={cn('flex cursor-pointer items-start gap-3 rounded-[10px] border px-3.5 py-3', current === value ? 'border-link bg-raised' : 'border-line')}
    >
      <input id={id} type="radio" name="scope" value={value} checked={current === value} onChange={() => onChange(value)} className="mt-1" />
      <span>
        <span className="block text-[15px] font-semibold">{title}</span>
        <span className="block text-[13.5px] text-muted">{text}</span>
      </span>
    </label>
  )
}

function TokenRow({ token, online }: { token: AccessToken; online: boolean }) {
  const queryClient = useQueryClient()
  const [asking, setAsking] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)

  async function revoke() {
    setBusy(true)
    setError(null)
    try {
      await del<void>(`account/tokens/${token.id}`)
      await queryClient.invalidateQueries({ queryKey: ['account', 'tokens'] })
    } catch (err) {
      setError(errorText(err, 'The token was not revoked.'))
      setBusy(false)
    }
  }

  return (
    <li>
      <Card className="flex flex-wrap items-center justify-between gap-4 p-5">
        <div className="min-w-0">
          <div className="flex flex-wrap items-center gap-2">
            <span className="text-[16px] font-semibold">{token.name}</span>
            <Chip tone={token.scope === 'write' ? 'amber' : 'blue'}>{token.scope === 'write' ? 'Write' : 'Read'}</Chip>
          </div>
          <div className="mt-1 text-[13.5px] text-muted">
            <code>{token.hint}…</code> · made {day(token.createdAt)} ·{' '}
            {token.lastUsedAt ? `last used ${day(token.lastUsedAt)}` : 'never used'} · expires {day(token.expiresAt)}
          </div>
          {error && <p className="mb-0 mt-2 text-[13px] text-err" role="alert">{error}</p>}
        </div>
        {asking ? (
          <div className="flex flex-wrap items-center gap-2">
            <span className="text-[13.5px]">Revoke it? The assistant stops at once.</span>
            <Button type="button" variant="danger" disabled={busy || !online} onClick={revoke}>
              {busy ? 'Revoking…' : 'Revoke'}
            </Button>
            <Button type="button" variant="ghost" disabled={busy} onClick={() => setAsking(false)}>
              Keep it
            </Button>
          </div>
        ) : (
          <Button type="button" variant="ghost" onClick={() => setAsking(true)} aria-label={`Revoke ${token.name}`}>
            Revoke…
          </Button>
        )}
      </Card>
    </li>
  )
}

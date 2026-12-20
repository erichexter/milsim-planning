import { useState, type FormEvent } from 'react'
import { useParams } from 'react-router'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { AlertTriangle, Download, Plus } from 'lucide-react'
import { Button, Card, Chip, Field, Input, Note } from '@/components/ui'
import { useOnline } from '@/hooks/useOnline'
import { API_BASE, ApiError, NetworkError, del, get, post, put, type RadioNet, type RadioView } from '@/lib/api'
import { readSession } from '@/lib/session'
import { cn } from '@/lib/utils'

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec']
const stamp = (iso: string) => {
  const d = new Date(iso)
  return `${MONTHS[d.getMonth()]} ${d.getDate()}, ${String(d.getHours()).padStart(2, '0')}:${String(d.getMinutes()).padStart(2, '0')}`
}
const mhz = (f: number) => f.toFixed(4).replace(/0+$/, '').replace(/\.$/, '')

function errorText(err: unknown, fallback: string) {
  return err instanceof ApiError || err instanceof NetworkError ? err.message : fallback
}

const CHECK: Record<RadioNet['check'], { text: string; tone: 'green' | 'red' | 'amber' }> = {
  ok: { text: 'OK', tone: 'green' },
  conflict: { text: 'Conflict', tone: 'red' },
  license: { text: 'License', tone: 'amber' },
  notInRegion: { text: 'Not in region', tone: 'red' },
}

/**
 * Radio, board CM2 (#1032). The plan sidebar around it is #1009's, so this is the panel on its own
 * until that lands.
 *
 * Every channel a leader can pick comes from the region's legal list; the API refuses anything
 * else. Conflicts are by frequency, so FRS 3 and GMRS 3 clash even though the labels differ.
 */
export function RadioPage() {
  const { planId = '' } = useParams()
  const qc = useQueryClient()
  const key = ['radio', planId]
  const { data, isError } = useQuery({ queryKey: key, queryFn: () => get<RadioView>(`/plans/${planId}/radio`), enabled: !!planId })
  const [editing, setEditing] = useState<string | 'new' | null>(null)
  const [regionOpen, setRegionOpen] = useState(false)
  const [csvError, setCsvError] = useState<string | null>(null)

  const frame = (inner: React.ReactNode) => <main className="mx-auto w-full max-w-[1180px] px-4 pb-16 pt-8 md:px-6 md:pt-10">{inner}</main>
  if (isError) return frame(<Note tone="error">Radio could not be loaded.</Note>)
  if (!data) return frame(<div className="h-40" aria-busy="true" />)

  const refresh = (next: RadioView) => {
    qc.setQueryData(key, next)
    setEditing(null)
    setRegionOpen(false)
  }

  /* The CSV comes from an authenticated route, so it is fetched with the session and handed to the
   * browser as a file, rather than opened as a link that would carry no sign-in. */
  async function downloadChirp() {
    setCsvError(null)
    try {
      const res = await fetch(`${API_BASE}/plans/${planId}/radio/chirp.csv`, {
        credentials: 'omit',
        headers: { Authorization: `Bearer ${readSession()?.token ?? ''}` },
      })
      if (!res.ok) throw new Error()
      const url = URL.createObjectURL(await res.blob())
      const a = document.createElement('a')
      a.href = url
      a.download = `${data!.shortName.toLowerCase().replace(/[^a-z0-9]+/g, '-')}-nets-chirp.csv`
      a.click()
      URL.revokeObjectURL(url)
    } catch {
      setCsvError('The CHIRP file did not download. Try again.')
    }
  }

  const services = [...new Set(data.channels.map((c) => c.label.split(' ')[0]))]
  const regionLine = [
    `Region: ${data.region.name}`,
    services.map((s) => (s === 'GMRS' ? 'GMRS (license needed)' : s)).join(', '),
    data.marshal ? `event marshals: ${data.marshal.label}` : null,
  ]
    .filter(Boolean)
    .join(' · ')

  return (
    <main data-testid="radio" className="mx-auto w-full max-w-[1180px] px-4 pb-16 pt-8 md:px-6 md:pt-10">
      <div className="flex flex-wrap items-start justify-between gap-4">
        <div>
          <h1 className="m-0 text-[28px] font-bold">Radio</h1>
          <p className="mb-0 mt-2 text-[15px] text-muted">
            {data.shortName}'s nets. Players see their own nets; {data.shortName} leaders see all of {data.shortName}'s.
          </p>
        </div>
        <div className="flex flex-wrap gap-3">
          <Button type="button" variant="ghost" onClick={downloadChirp}>
            <Download size={16} aria-hidden /> CHIRP CSV
          </Button>
          {data.canEdit && (
            <Button type="button" onClick={() => setEditing('new')}>
              <Plus size={16} aria-hidden /> Add net
            </Button>
          )}
        </div>
      </div>
      {csvError && <Note tone="error" className="mt-4">{csvError}</Note>}

      <div className={cn('mt-8 grid gap-4', data.canEdit && 'lg:grid-cols-[2fr_1fr]')}>
        <div className="min-w-0">
          <div className="flex flex-wrap items-center justify-between gap-2 text-[14.5px]">
            <span data-testid="region-line">{regionLine}</span>
            {data.canEdit && (
              <button type="button" className="text-link hover:underline" onClick={() => setRegionOpen((o) => !o)}>
                Change region
              </button>
            )}
          </div>
          {regionOpen && <RegionForm planId={planId} view={data} onSaved={refresh} />}

          {data.conflicts.map((c) => (
            <div
              key={c.frequencyMHz}
              role="alert"
              className="mt-4 flex items-start gap-3 rounded-note border border-err-line bg-err-bg px-4 py-3"
              data-testid="conflict"
            >
              <AlertTriangle size={18} aria-hidden className="mt-0.5 shrink-0 text-err" />
              <div>
                <div className="text-[15px] font-semibold">
                  {c.marshal
                    ? `${c.nets.join(' and ')} ${c.nets.length === 1 ? 'is' : 'are'} on ${c.channelLabel} (${mhz(c.frequencyMHz)}), the event's marshal net`
                    : `Conflict: ${c.channelLabel} (${mhz(c.frequencyMHz)}) is used by ${c.nets.join(' and ')}`}
                </div>
                <div className="text-[13.5px] text-muted">
                  {c.marshal ? 'Keep clear of the marshals. Move it to another channel.' : `Those ${data.shortName} nets would talk over each other. Move one of them.`}
                </div>
              </div>
            </div>
          ))}

          {editing === 'new' && <NetForm planId={planId} view={data} onSaved={refresh} onCancel={() => setEditing(null)} />}

          <Card className="mt-4 relative overflow-x-auto">
            <table className="w-full min-w-[560px] border-collapse text-[14.5px]" data-testid="nets">
              <thead>
                <tr className="text-left text-[11.5px] font-bold uppercase tracking-wide text-muted">
                  <th className="px-4 py-3">Net</th>
                  <th className="px-4 py-3">Unit</th>
                  <th className="px-4 py-3">Primary</th>
                  <th className="px-4 py-3">Alternate</th>
                  <th className="px-4 py-3">Check</th>
                  {data.canEdit && <th className="px-4 py-3"><span className="sr-only">Edit</span></th>}
                </tr>
              </thead>
              <tbody>
                {data.nets.length === 0 && (
                  <tr>
                    <td colSpan={6} className="border-t border-line px-4 py-6 text-muted">
                      No nets yet.{data.canEdit ? ' Add one for the side, then one for each platoon.' : ''}
                    </td>
                  </tr>
                )}
                {data.nets.map((n) =>
                  editing === n.id ? (
                    <tr key={n.id}>
                      <td colSpan={6} className="border-t border-line p-0">
                        <NetForm planId={planId} view={data} net={n} onSaved={refresh} onCancel={() => setEditing(null)} />
                      </td>
                    </tr>
                  ) : (
                    <tr key={n.id} className={cn('border-t border-line', n.check === 'conflict' && 'bg-err-bg')}>
                      <td className="px-4 py-3 font-semibold">{n.name}</td>
                      <td className="px-4 py-3">{n.unitName}</td>
                      <td className={cn('px-4 py-3 font-mono', n.check === 'conflict' && 'text-err')}>{n.primary.label}</td>
                      <td className="px-4 py-3 font-mono">{n.alternate?.label ?? '—'}</td>
                      <td className="px-4 py-3">
                        <Chip tone={CHECK[n.check].tone}>{CHECK[n.check].text}</Chip>
                      </td>
                      {data.canEdit && (
                        <td className="px-4 py-3 text-right">
                          <button type="button" className="text-link hover:underline" onClick={() => setEditing(n.id)} aria-label={`Edit ${n.name}`}>
                            Edit
                          </button>
                        </td>
                      )}
                    </tr>
                  ),
                )}
                {data.marshal && (
                  <tr className="border-t border-line text-muted">
                    <td className="px-4 py-3 font-semibold">Marshals</td>
                    <td className="px-4 py-3">The event (avoid)</td>
                    <td className="px-4 py-3 font-mono">{data.marshal.label}</td>
                    <td className="px-4 py-3">—</td>
                    <td className="px-4 py-3">
                      <Chip>Reserved</Chip>
                    </td>
                    {data.canEdit && <td />}
                  </tr>
                )}
              </tbody>
            </table>
          </Card>

          <p className="mb-0 mt-4 text-[13.5px] text-muted">{data.region.note} Licensed bands such as amateur 2 m are not offered.</p>
          {data.region.id === 'US' && (
            <p className="mb-0 mt-2 text-[13.5px] text-warn">FRS channels need Part 95 FRS-certified radios. A radio programmed from a CHIRP file is not one.</p>
          )}
        </div>

        {data.canEdit && (
          <Card className="p-5" data-testid="change-log">
            <h2 className="m-0 text-[17px] font-semibold">Change log</h2>
            <p className="mb-0 mt-1 text-[13px] text-muted">Co-leaders only.</p>
            {data.log.length === 0 ? (
              <p className="mb-0 mt-4 text-[14px] text-muted">No changes yet.</p>
            ) : (
              <ul className="m-0 mt-2 list-none p-0">
                {data.log.map((l, i) => (
                  <li key={i} className="border-b border-line py-3 last:border-b-0">
                    <div className="font-mono text-[12.5px] text-muted">
                      {stamp(l.at)} · {l.who}
                    </div>
                    <div className="mt-1 text-[14.5px]">{l.text}</div>
                  </li>
                ))}
              </ul>
            )}
          </Card>
        )}
      </div>
    </main>
  )
}

function ChannelSelect({ id, view, value, onChange, optional }: { id: string; view: RadioView; value: string; onChange: (v: string) => void; optional?: boolean }) {
  return (
    <select
      id={id}
      value={value}
      onChange={(e) => onChange(e.target.value)}
      className="h-10 w-full rounded-control border border-control bg-ink px-3 text-[15px] text-fg"
    >
      {optional ? <option value="">None</option> : <option value="" disabled>Choose a channel</option>}
      {view.channels.map((c) => (
        <option key={c.id} value={c.id}>
          {c.label} · {mhz(c.frequencyMHz)}
          {c.needsLicense ? ' · license' : ''}
          {c.lowPower ? ' · low power' : ''}
        </option>
      ))}
    </select>
  )
}

function NetForm({ planId, view, net, onSaved, onCancel }: { planId: string; view: RadioView; net?: RadioNet; onSaved: (v: RadioView) => void; onCancel: () => void }) {
  const online = useOnline()
  const [name, setName] = useState(net?.name ?? '')
  const [unit, setUnit] = useState(net?.unitId ?? '')
  const [primary, setPrimary] = useState(net?.primary.id ?? '')
  const [alternate, setAlternate] = useState(net?.alternate?.id ?? '')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const kind = view.units.find((u) => u.id === unit)?.kind

  async function save(e: FormEvent) {
    e.preventDefault()
    setBusy(true)
    setError(null)
    const body = {
      name,
      platoonId: kind === 'platoon' ? unit : null,
      squadId: kind === 'squad' ? unit : null,
      primaryChannel: primary,
      alternateChannel: alternate || null,
    }
    try {
      onSaved(net ? await put<RadioView>(`/plans/${planId}/radio/nets/${net.id}`, body) : await post<RadioView>(`/plans/${planId}/radio/nets`, body))
    } catch (err) {
      setError(errorText(err, 'The net was not saved.'))
      setBusy(false)
    }
  }

  async function remove() {
    if (!net) return
    setBusy(true)
    try {
      onSaved(await del<RadioView>(`/plans/${planId}/radio/nets/${net.id}`))
    } catch (err) {
      setError(errorText(err, 'The net was not removed.'))
      setBusy(false)
    }
  }

  return (
    <form onSubmit={save} className="mt-4 grid gap-4 rounded-card border border-line bg-panel p-5 md:grid-cols-2" data-testid="net-form">
      <Field label="Net name" htmlFor="net-name" required>
        <Input id="net-name" value={name} maxLength={32} onChange={(e) => setName(e.target.value)} />
      </Field>
      <Field label="Unit" htmlFor="net-unit">
        <select id="net-unit" value={unit} onChange={(e) => setUnit(e.target.value)} className="h-10 w-full rounded-control border border-control bg-ink px-3 text-[15px] text-fg">
          <option value="">{view.shortName} command (the whole side)</option>
          {view.units.map((u) => (
            <option key={u.id} value={u.id}>
              {u.kind === 'squad' ? `Squad ${u.name}` : u.name}
            </option>
          ))}
        </select>
      </Field>
      <Field label="Primary" htmlFor="net-primary" required>
        <ChannelSelect id="net-primary" view={view} value={primary} onChange={setPrimary} />
      </Field>
      <Field label="Alternate" htmlFor="net-alternate">
        <ChannelSelect id="net-alternate" view={view} value={alternate} onChange={setAlternate} optional />
      </Field>
      {error && <Note tone="error" className="md:col-span-2">{error}</Note>}
      <div className="flex flex-wrap gap-3 md:col-span-2">
        <Button type="submit" disabled={busy || !online || !name.trim() || !primary}>
          {busy ? 'Saving…' : net ? 'Save net' : 'Add net'}
        </Button>
        <Button type="button" variant="ghost" onClick={onCancel} disabled={busy}>
          Cancel
        </Button>
        {net && (
          <Button type="button" variant="danger" onClick={remove} disabled={busy || !online} className="md:ml-auto">
            Remove net
          </Button>
        )}
      </div>
    </form>
  )
}

function RegionForm({ planId, view, onSaved }: { planId: string; view: RadioView; onSaved: (v: RadioView) => void }) {
  const [region, setRegion] = useState(view.region.id)
  const [marshal, setMarshal] = useState(view.marshal?.id ?? '')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  // The marshal list follows the region chosen here, which may not be the saved one yet.
  const sameRegion = region === view.region.id

  async function save(e: FormEvent) {
    e.preventDefault()
    setBusy(true)
    setError(null)
    try {
      onSaved(await put<RadioView>(`/plans/${planId}/radio/settings`, { region, marshalChannel: sameRegion ? marshal || null : null }))
    } catch (err) {
      setError(errorText(err, 'The region was not saved.'))
      setBusy(false)
    }
  }

  return (
    <form onSubmit={save} className="mt-3 grid gap-4 rounded-card border border-line bg-panel p-5 md:grid-cols-2" data-testid="region-form">
      <Field label="Region" htmlFor="radio-region">
        <select id="radio-region" value={region} onChange={(e) => setRegion(e.target.value)} className="h-10 w-full rounded-control border border-control bg-ink px-3 text-[15px] text-fg">
          {view.regions.map((r) => (
            <option key={r.id} value={r.id}>
              {r.name}
            </option>
          ))}
        </select>
      </Field>
      <Field label="The event's marshal net" htmlFor="radio-marshal" hint={sameRegion ? 'Your side keeps clear of it.' : 'Save the region first, then mark the marshal net.'}>
        {sameRegion ? (
          <ChannelSelect id="radio-marshal" view={view} value={marshal} onChange={setMarshal} optional />
        ) : (
          <Input id="radio-marshal" value="" readOnly />
        )}
      </Field>
      {error && <Note tone="error" className="md:col-span-2">{error}</Note>}
      <div className="md:col-span-2">
        <Button type="submit" disabled={busy}>
          {busy ? 'Saving…' : 'Save'}
        </Button>
      </div>
    </form>
  )
}

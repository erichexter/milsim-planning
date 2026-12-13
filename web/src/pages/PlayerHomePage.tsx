import { useEffect, useState } from 'react'
import { Link, useNavigate, useParams } from 'react-router'
import { useQuery } from '@tanstack/react-query'
import { ArrowLeftRight, Shield } from 'lucide-react'
import { Button, Card, Chip, Note } from '@/components/ui'
import { useOnline } from '@/hooks/useOnline'
import { GetTrackingCard } from '@/components/GetTrackingCard'
import { ApiError, NetworkError, get, post, type PlayerHome } from '@/lib/api'
import { formatDates } from '@/lib/utils'

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec']
const DAYS = ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat']
const hhmm = (t: string | null) => (t ? t.slice(0, 5) : null)

/** "6d 21:14:08", counting to the gate. */
function left(ms: number) {
  const s = Math.max(0, Math.floor(ms / 1000))
  const d = Math.floor(s / 86400)
  const pad = (n: number) => String(n).padStart(2, '0')
  return `${d}d ${pad(Math.floor((s % 86400) / 3600))}:${pad(Math.floor((s % 3600) / 60))}:${pad(s % 60)}`
}

/** "Sat Dec 12, 06:30", from the plan's own calendar day and time (not the reader's zone). */
function gateDay(on: string | null, time: string | null) {
  if (!on) return null
  const [y, m, d] = on.split('-').map(Number)
  const day = DAYS[new Date(Date.UTC(y, m - 1, d)).getUTCDay()]
  return `${day} ${MONTHS[m - 1]} ${d}${time ? `, ${time}` : ''}`
}

const roleChip: Record<PlayerHome['unitRole'], string | null> = { Player: null, SquadLeader: 'Squad leader', PlatoonLeader: 'Platoon leader' }

/**
 * My assignment, the player home: boards P05 (phone) and P06 (desktop), #1037.
 *
 * Everything here is the reader's own: their unit, their squad by callsign, their nets, the news
 * sent to them. The API gives nothing else, so the page cannot show it.
 */
export function PlayerHomePage() {
  const { planId = '' } = useParams()
  const navigate = useNavigate()
  const online = useOnline()
  const { data, isError, error } = useQuery({ queryKey: ['my-home', planId], queryFn: () => get<PlayerHome>(`/plans/${planId}/my-home`), enabled: !!planId })
  const [now, setNow] = useState(() => Date.now())
  const [asking, setAsking] = useState(false)
  const [busy, setBusy] = useState(false)
  const [failed, setFailed] = useState<string | null>(null)

  useEffect(() => {
    const t = setInterval(() => setNow(Date.now()), 1000)
    return () => clearInterval(t)
  }, [])

  const frame = (inner: React.ReactNode) => <main className="mx-auto w-full max-w-[1120px] px-4 pb-16 pt-8 md:px-6">{inner}</main>
  if (isError)
    return frame(
      <Note tone="error">{error instanceof ApiError && error.status === 404 ? 'You do not have a place on this side.' : 'Your assignment could not be loaded.'}</Note>,
    )
  if (!data) return frame(<div className="h-40" aria-busy="true" />)

  async function giveUp() {
    setBusy(true)
    setFailed(null)
    try {
      await post(`/plans/${planId}/give-up-place`)
      navigate('/plans')
    } catch (err) {
      setFailed(err instanceof ApiError || err instanceof NetworkError ? err.message : 'Your place was not given up.')
      setBusy(false)
    }
  }

  const unit = data.squadName ?? data.platoonName ?? 'Not in a squad yet'
  const where = [data.squadName ? data.platoonName : null, data.sideName].filter(Boolean).join(' · ')
  const facts = [
    data.platoonLeader && `Platoon leader ${data.platoonLeader}`,
    data.factionLeader && `faction leader ${data.factionLeader}`,
    data.squadName && `${data.squad.length} in your squad`,
  ].filter(Boolean)
  const gateMs = data.gateOpensAt ? new Date(data.gateOpensAt).getTime() - now : null
  const chip = roleChip[data.unitRole]
  const leader = data.factionLeader ?? 'the faction leader'

  return (
    <main data-testid="player-home" className="mx-auto w-full max-w-[1120px] px-4 pb-16 pt-8 md:px-6">
      <div className="flex flex-wrap items-start justify-between gap-4">
        <div>
          <h1 className="m-0 text-[28px] font-bold">My assignment</h1>
          <p className="mb-0 mt-1 text-[15px] text-muted">
            {data.eventName} · {formatDates(data.startsOn, data.endsOn)}
          </p>
        </div>
        <div className="hidden flex-wrap items-center gap-4 md:flex">
          <button type="button" className="text-[15px] font-semibold text-err hover:underline" onClick={() => setAsking(true)}>
            I can't come: give up my place
          </button>
          <Link to={`/plans/${planId}/request-change`} className="inline-flex h-10 items-center gap-2 rounded-control border border-line bg-panel px-4 text-[15px] font-semibold text-fg no-underline hover:bg-raised">
            <ArrowLeftRight size={16} aria-hidden /> Ask to change squad
          </Link>
        </div>
      </div>

      {asking && (
        <Card className="mt-6 border-err-line p-5" data-testid="give-up">
          <div className="text-[16px] font-semibold">Give up your place on {data.shortName}?</div>
          <p className="mb-0 mt-1 text-[14px] text-muted">
            Your place goes to the next person waiting, and you lose access to {data.shortName}'s plan. Playing for OPFOR instead? Give up your place here first.
          </p>
          {failed && <Note tone="error" className="mt-3">{failed}</Note>}
          <div className="mt-4 flex flex-wrap gap-3">
            <Button type="button" variant="danger" disabled={busy || !online} onClick={giveUp}>
              {busy ? 'Giving up…' : 'Give up my place'}
            </Button>
            <Button type="button" variant="ghost" onClick={() => setAsking(false)} disabled={busy}>
              Keep my place
            </Button>
          </div>
        </Card>
      )}

      {/* min-w-0 on every child: a grid item will not shrink below its content, so one long callsign
          or net name pushed the whole page sideways at 320 and 360 (#1080). */}
      <div className="mt-6 grid gap-4 lg:grid-cols-[1.4fr_1fr] [&>*]:min-w-0">
        <Card className="border-t-4 border-t-blufor p-5" data-testid="unit-card">
          <div className="flex items-start gap-4">
            <span className="flex h-12 w-12 shrink-0 items-center justify-center rounded-note bg-teal-chip" aria-hidden>
              <Shield size={20} className="text-blufor" />
            </span>
            <div className="min-w-0">
              <div className="break-words text-[24px] font-bold">{unit}</div>
              <div className="text-[14.5px] text-muted">{where}</div>
            </div>
          </div>
          <div className="mt-4 flex flex-wrap gap-2">
            {chip && <Chip tone="green">{chip}</Chip>}
            <Chip tone="teal">{data.shortName}</Chip>
          </div>
          {facts.length > 0 && <div className="mt-4 border-t border-line pt-3 text-[14.5px]">{facts.join(' · ')}</div>}
        </Card>

        <Card className="p-5" data-testid="countdown">
          <div className="text-[12px] font-bold uppercase tracking-wide text-muted">Gate opens in</div>
          <div className="mt-2 font-mono text-[26px] font-bold min-[400px]:text-[32px]">{gateMs === null ? '—' : left(gateMs)}</div>
          <div className="text-[14px] text-muted">
            {gateDay(data.startsOn, hhmm(data.gateOpensAtTime) ?? hhmm(data.startsAtTime)) ?? 'Dates not set'}
            {data.gateOpensAtTime && data.startsAtTime && ` · game starts ${hhmm(data.startsAtTime)}`}
          </div>
        </Card>

        {data.squadName && (
          <Card className="p-5">
            <h2 className="m-0 text-[17px] font-semibold">Your squad · {data.squadName}</h2>
            <ul className="m-0 mt-2 list-none p-0" data-testid="squad">
              {data.squad.map((m, i) => (
                <li key={i} className="flex flex-wrap items-center justify-between gap-x-3 gap-y-1 border-b border-line py-2.5 last:border-b-0">
                  <span>
                    <span className="inline-block w-24 break-words font-mono text-[14px] font-bold">{m.callsign ?? '—'}</span>
                    <span className="text-[14.5px] text-muted">{m.name}{m.isMe ? ' (you)' : ''}</span>
                  </span>
                  <span className="text-[13.5px]">
                    {m.askedToMove ? <span className="text-warn">asked to move</span> : <span className="text-muted">{m.role ?? ''}</span>}
                  </span>
                </li>
              ))}
            </ul>
          </Card>
        )}

        <div className="flex flex-col gap-4">
          <Card className="p-5" data-testid="nets">
            <div className="text-[12px] font-bold uppercase tracking-wide text-muted">Your radio nets</div>
            {data.nets.length === 0 ? (
              <p className="mb-0 mt-2 text-[14px] text-muted">No nets yet.</p>
            ) : (
              <ul className="m-0 mt-2 list-none p-0">
                {data.nets.map((n) => (
                  <li key={n.name} className="flex flex-wrap items-baseline justify-between gap-x-3 py-1 text-[14.5px]">
                    <span className="min-w-0 break-words">
                      {n.name} <span className="text-muted">({n.unitName})</span>
                    </span>
                    <span className="font-mono">
                      <span className="font-bold">{n.primary}</span>
                      <span className="ml-3 text-muted">{n.alternate ?? '—'}</span>
                    </span>
                  </li>
                ))}
              </ul>
            )}
          </Card>

          <Card className="p-5" data-testid="news">
            <h2 className="m-0 text-[17px] font-semibold">From {data.shortName}'s leaders</h2>
            {data.announcements.length === 0 ? (
              <p className="mb-0 mt-2 text-[14px] text-muted">Nothing yet.</p>
            ) : (
              data.announcements.map((a, i) => (
                <div key={i} className="mt-3 border-b border-line pb-3 last:border-b-0">
                  <div className="text-[15.5px] font-semibold">{a.subject}</div>
                  <div className="mt-1 whitespace-pre-wrap text-[14.5px]">{a.body}</div>
                </div>
              ))
            )}
          </Card>
        </div>
      </div>

      {data.status !== 'InTracking' && (
        <p className="mt-6 text-[14px] text-muted">
          When {leader} sends {data.shortName} to BLUFOR Tracking, your assignment and nets go to your phone too.
        </p>
      )}

      {/* The app is where the squad lives on game day, so the player page carries the store links too (#1385). */}
      <GetTrackingCard side={data.shortName} leader={leader} sent={data.status === 'InTracking'} />

      {/* The phone keeps both actions at the foot of the page, as P05 draws them. */}
      <div className="mt-6 flex flex-col gap-3 md:hidden">
        <Link to={`/plans/${planId}/request-change`} className="text-[15px] font-semibold text-link no-underline">
          {data.changeRequestPending ? 'Your change request is waiting' : 'Ask to change squad'}
        </Link>
        <button type="button" className="text-left text-[15px] font-semibold text-err" onClick={() => setAsking(true)}>
          I can't come: give up my place
        </button>
        <p className="m-0 text-[13.5px] text-muted">Playing for OPFOR instead? Give up your place here first.</p>
      </div>
    </main>
  )
}

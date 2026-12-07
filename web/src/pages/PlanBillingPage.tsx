import { useQuery } from '@tanstack/react-query'
import type { ReactNode } from 'react'
import { Card, Chip } from '@/components/ui'
import { SettingsNav } from '@/components/SettingsNav'
import { get, type AccountBillingView } from '@/lib/api'
import { LoadError } from './MyPlansPage'

/** "1.2 GB", "340 MB", "0 MB": a size a person reads, never raw bytes. */
function fileSize(bytes: number): string {
  const gb = bytes / 1_000_000_000
  if (gb >= 1) return `${gb.toFixed(1)} GB`
  const mb = bytes / 1_000_000
  return `${mb < 10 && mb > 0 ? mb.toFixed(1) : Math.round(mb)} MB`
}

/**
 * S02, Plan and billing (#1012). BLUFOR Planning is free during the beta (Q9), so there are no tiers,
 * no price and no card: just that, and a small summary of what the person has made this year.
 *
 * The tiles are real counts from the person's own sides. A number nobody can stand behind is worse
 * than no number, so a leader with nothing yet sees zero, not a sample figure.
 */
export function PlanBillingPage() {
  const billing = useQuery({ queryKey: ['account', 'billing'], queryFn: () => get<AccountBillingView>('account/billing') })
  const b = billing.data

  return (
    <div className="md:flex">
      <SettingsNav />
      <main className="w-full max-w-[860px] px-4 pb-16 pt-6 md:px-12 md:pt-9" data-testid="plan-billing">
        <h1 className="m-0 text-[28px] font-bold">Plan and billing</h1>

        <Card className="mt-6 p-6">
          <Chip tone="green">Beta</Chip>
          <div className="mt-4 text-[24px] font-bold">Free during beta</div>
          <p className="mb-0 mt-1 text-[15px] text-muted">BLUFOR Planning is in beta.</p>
          <p className="mb-0 mt-5 text-[15px]">No card on file.</p>
        </Card>

        <h2 className="mb-0 mt-8 text-[17px] font-semibold">This year</h2>

        {billing.isError && <LoadError error={billing.error} onRetry={() => billing.refetch()} what="Your summary did not load" />}
        {billing.isPending && <div className="skeleton mt-3 h-28 w-full rounded-[12px]" aria-label="Loading your summary" />}

        {b && (
          <div className="mt-3 grid gap-4 sm:grid-cols-3">
            <Stat testId="stat-sides-planned" label="Sides planned" value={String(b.sidesPlanned)} sub="this year" />
            <Stat
              testId="stat-largest-side"
              label="Largest side"
              value={b.largestSideName ? `${b.largestSidePlayers} players` : '—'}
              sub={b.largestSideName ?? 'No sides yet'}
            />
            <Stat testId="stat-files-stored" label="Files stored" value={fileSize(b.filesStoredBytes)} sub="Briefing and map files" />
          </div>
        )}
      </main>
    </div>
  )
}

function Stat({ testId, label, value, sub }: { testId: string; label: string; value: ReactNode; sub: string }) {
  return (
    <Card className="p-5" data-testid={testId}>
      <div className="text-[12px] font-semibold uppercase tracking-wide text-muted">{label}</div>
      <div className="mt-2 text-[26px] font-bold leading-none">{value}</div>
      <div className="mt-2 text-[13.5px] text-muted">{sub}</div>
    </Card>
  )
}

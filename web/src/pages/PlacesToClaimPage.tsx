import { useState } from 'react'
import { useParams } from 'react-router'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Check, Link2 } from 'lucide-react'
import { Button, Card, Chip, Note } from '@/components/ui'
import { ClaimLinks } from '@/components/ClaimLinks'
import { del, get, post, type PlaceRow, type PlacesView } from '@/lib/api'
import type { ClaimLinkItem } from '@/lib/claimLinks'

/**
 * C03b, "Places to claim" (#1002).
 *
 * The leader pasted names with no addresses. Each one is a place somebody can claim, and this is
 * where the leader hands out the links and checks who picked which name.
 */
export function PlacesToClaimPage() {
  const { planId = '' } = useParams()
  const qc = useQueryClient()
  const key = ['places', planId]
  const [copied, setCopied] = useState<string | null>(null)
  /* New links made on this page. The server shows each one once, so this state is the only copy. */
  const [fresh, setFresh] = useState<ClaimLinkItem[]>([])

  const { data, isError } = useQuery({
    queryKey: key,
    queryFn: () => get<PlacesView>(`/plans/${planId}/recruiting/places`),
    enabled: !!planId,
  })

  const approve = useMutation({
    mutationFn: (placeId: string) => post<void>(`/plans/${planId}/recruiting/approvals/${placeId}`),
    onSuccess: () => void qc.invalidateQueries({ queryKey: key }),
  })
  const notHim = useMutation({
    mutationFn: (placeId: string) => del<void>(`/plans/${planId}/recruiting/places/${placeId}/claim`),
    onSuccess: () => void qc.invalidateQueries({ queryKey: key }),
  })

  const newLink = useMutation({
    mutationFn: (placeId: string) => post<ClaimLinkItem>(`/plans/${planId}/recruiting/places/${placeId}/link`),
    onSuccess: (link) => {
      /* A second new link for the same person replaces the first: the first no longer works. */
      setFresh((all) => [...all.filter((l) => l.name !== link.name), link])
      void qc.invalidateQueries({ queryKey: key })
    },
  })

  if (isError) {
    return (
      <main className="mx-auto w-full max-w-[1120px] px-4 pb-16 pt-8 md:px-6 md:pt-10">
        <Note tone="error">Places to claim could not be loaded.</Note>
      </main>
    )
  }
  if (!data) return <main className="mx-auto h-64 w-full max-w-[1120px] px-4 pt-8" aria-busy="true" />

  const shareUrl = data.slug ? `https://${window.location.host}/plan/join/${data.slug}` : null

  async function copy(text: string, what: string) {
    try {
      await navigator.clipboard.writeText(text)
      setCopied(what)
      setTimeout(() => setCopied(null), 2000)
    } catch {
      /* Some app views refuse the clipboard. The link is selectable text, so it is still usable. */
    }
  }

  return (
    <main data-testid="places-to-claim" className="mx-auto flex w-full max-w-[1120px] flex-col gap-5 px-4 pb-16 pt-8 md:px-6 md:pt-10">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div className="min-w-0">
          <h1 className="m-0 text-[26px] font-bold tracking-tight">Places to claim</h1>
          <p data-testid="places-counts" className="mt-1 m-0 text-[13px] text-muted">
            {data.places.length} {data.places.length === 1 ? 'name' : 'names'} with no email
            {' · '}{data.claimed} claimed so far
            {' · '}{data.open} open
            {data.needApproval > 0 && ` · ${data.needApproval} to approve`}
          </p>
        </div>
        {shareUrl && (
          <Button onClick={() => copy(shareUrl, 'share')}>
            {copied === 'share' ? <Check size={15} aria-hidden /> : <Link2 size={15} aria-hidden />}
            {' '}Copy the {data.sideName} link
          </Button>
        )}
      </div>

      <Card className="flex flex-col gap-2 p-5">
        <h2 className="m-0 text-[15px] font-semibold">Names now, emails later</h2>
        <p className="m-0 text-[13.5px] text-muted">
          Share the {data.sideName} link in your Facebook group or group text. Each player confirms
          their own email, picks their name from your list and fills in a callsign. A name picked
          from the list waits for you or a co-leader; a player who opens their own claim link
          is in at once. Make a link for a name with New link, then message it to that person.
        </p>
      </Card>

      <Card className="relative overflow-x-auto p-0">
        <table className="w-full min-w-[720px] border-collapse text-left">
          <thead>
            <tr className="border-b border-line text-[11.5px] uppercase tracking-wider text-muted">
              <th className="px-4 py-3 font-semibold">Name on your list</th>
              <th className="px-4 py-3 font-semibold">From</th>
              <th className="px-4 py-3 font-semibold">Status</th>
              <th className="px-4 py-3 font-semibold">Email</th>
              <th className="px-4 py-3 font-semibold" />
            </tr>
          </thead>
          <tbody data-testid="place-rows">
            {data.places.map((p) => (
              <tr key={p.id} className="border-b border-line last:border-0">
                <td className="px-4 py-3 text-[14px] font-medium">{p.name}</td>
                <td className="px-4 py-3 text-[13.5px] text-muted">{p.from ?? '—'}</td>
                <td className="px-4 py-3"><Status row={p} /></td>
                <td className="px-4 py-3 text-[13.5px] text-muted">
                  {p.email ? `${p.email}${p.hasAccount ? ' (confirmed)' : ''}` : '—'}
                </td>
                <td className="px-4 py-3 text-right text-[13.5px]">
                  {p.status === 'needsApproval' && (
                    <span className="whitespace-nowrap">
                      <button type="button" className="font-semibold text-link"
                              onClick={() => approve.mutate(p.id)}>Approve</button>
                      {' · '}
                      <button type="button" className="font-semibold text-link"
                              onClick={() => notHim.mutate(p.id)}>Not them</button>
                    </span>
                  )}
                  {(p.status === 'open' || p.status === 'closed') && (
                    <button type="button" className="font-semibold text-link"
                            aria-label={`New link for ${p.name}`}
                            disabled={newLink.isPending}
                            onClick={() => newLink.mutate(p.id)}>New link</button>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </Card>

      {newLink.isError && <Note tone="error">A new link could not be made. Try again.</Note>}
      <ClaimLinks links={fresh} title="New links" />

      {data.places.length === 0 && (
        <Note tone="info">
          No names waiting. Paste a list with no email addresses and each name becomes a place to claim.
        </Note>
      )}

      <Note tone="info">
        Open places do not go to Tracking. You can chase them or remove them before you send.
      </Note>
    </main>
  )
}

function Status({ row }: { row: PlaceRow }) {
  if (row.status === 'needsApproval') return <Chip tone="amber">Claimed, approve?</Chip>
  if (row.status === 'claimedByOwnLink') return <Chip tone="green">Claimed by own link</Chip>
  if (row.status === 'closed') return <Chip tone="neutral">Closed</Chip>
  return <Chip tone="neutral">Open</Chip>
}

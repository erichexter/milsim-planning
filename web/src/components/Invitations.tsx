import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Check, Mail, X } from 'lucide-react'
import { Button, Card, Note } from '@/components/ui'
import { get, post, type PendingInvitations } from '@/lib/api'
import { formatDates } from '@/lib/utils'

/**
 * "You were added to <side> for <event>. Accept / Decline" (M0 review M2).
 *
 * These are roster rows naming this person's address that nobody holds. Until they accept, they are not
 * on the plan and the plan's leader cannot email them — which is the point: confirming an address used
 * to join every side that had pasted it in.
 *
 * Nothing is shown when there are none, so the page is unchanged for almost everybody.
 */
export function Invitations() {
  const client = useQueryClient()
  const [failed, setFailed] = useState<string | null>(null)

  const invitations = useQuery({
    queryKey: ['invitations'],
    queryFn: () => get<PendingInvitations>('account/invitations'),
    retry: 1,
  })

  const decide = useMutation({
    mutationFn: ({ id, action }: { id: string; action: 'accept' | 'decline' }) =>
      post<void>(`account/invitations/${id}/${action}`),
    onMutate: () => setFailed(null),
    onSuccess: async () => {
      // Accepting puts them on a side, so the plans list changes too.
      await Promise.all([
        client.invalidateQueries({ queryKey: ['invitations'] }),
        client.invalidateQueries({ queryKey: ['plans'] }),
      ])
    },
    onError: () => setFailed('That did not go through. Nothing changed — try again.'),
  })

  const declineAll = useMutation({
    mutationFn: (senderAccountId: string) =>
      post<{ declined: number }>(`account/invitations/decline-all-from/${senderAccountId}`),
    onMutate: () => setFailed(null),
    onSuccess: async () => {
      await Promise.all([
        client.invalidateQueries({ queryKey: ['invitations'] }),
        client.invalidateQueries({ queryKey: ['plans'] }),
      ])
    },
    onError: () => setFailed('That did not go through. Nothing changed — try again.'),
  })

  // A failure to load this list must not take the plans page down with it: it is an extra, not the page.
  const items = invitations.data?.items ?? []
  const total = invitations.data?.total ?? 0
  if (items.length === 0) return null

  const fromSameSender = (senderId: string) =>
    items.filter((i) => i.invitedByAccountId === senderId).length

  return (
    <section className="mt-8 first:mt-6" aria-labelledby="invitations-heading">
      <h2 id="invitations-heading" className="mb-3 text-[12px] font-bold uppercase tracking-wider text-muted">
        Invitations
      </h2>

      {failed && (
        <Note tone="warn" className="mb-3">
          {failed}
        </Note>
      )}

      <ul className="m-0 flex list-none flex-col gap-3 p-0">
        {items.map((invite) => {
          const busy = decide.isPending && decide.variables?.id === invite.eventPlayerId
          return (
            <li key={invite.eventPlayerId}>
              <Card className="flex flex-col gap-4 p-4 md:flex-row md:items-center md:p-5">
                <span
                  className="flex h-11 w-11 shrink-0 items-center justify-center rounded-[10px] bg-[#1E2A3A] text-[#8FB4E3]"
                  aria-hidden
                >
                  <Mail size={18} />
                </span>

                <div className="min-w-0 flex-1">
                  <div className="text-[17px] font-semibold">
                    You were added to {invite.sideName}
                  </div>
                  <div className="text-[14px] text-muted">
                    {invite.eventName}
                    {invite.startsOn ? ` · ${formatDates(invite.startsOn, null)}` : ''}
                    {invite.invitedBy ? ` · by ${invite.invitedBy}` : ''}
                  </div>
                  <div className="mt-1 text-[13px] text-muted">
                    On their roster as {invite.playerName}. You are not on this side until you accept, and
                    they cannot email you before then.
                  </div>
                </div>

                <div className="flex shrink-0 gap-2">
                  <Button
                    onClick={() => decide.mutate({ id: invite.eventPlayerId, action: 'accept' })}
                    disabled={busy}
                  >
                    <Check size={16} aria-hidden /> Accept
                  </Button>
                  <Button
                    variant="ghost"
                    onClick={() => decide.mutate({ id: invite.eventPlayerId, action: 'decline' })}
                    disabled={busy}
                  >
                    <X size={16} aria-hidden /> Decline
                  </Button>
                  {/*
                    Only offered when this sender has more than one waiting: somebody who pastes an
                    address into plan after plan should be dismissible once rather than row by row.
                  */}
                  {invite.invitedByAccountId && fromSameSender(invite.invitedByAccountId) > 1 && (
                    <Button
                      variant="ghost"
                      onClick={() => declineAll.mutate(invite.invitedByAccountId!)}
                      disabled={declineAll.isPending}
                      title={`Turn down all ${fromSameSender(invite.invitedByAccountId)} invitations from ${invite.invitedBy}`}
                    >
                      Decline all from {invite.invitedBy}
                    </Button>
                  )}
                </div>
              </Card>
            </li>
          )
        })}
      </ul>

      <p className="mb-0 mt-3 text-[13px] text-muted">
        Declining is final: that side will not ask again.
        {total > items.length && ` ${total - items.length} more are not shown.`}
      </p>
    </section>
  )
}

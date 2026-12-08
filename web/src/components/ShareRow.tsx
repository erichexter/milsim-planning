import { useState } from 'react'

type Props = {
  url: string
  sideName: string
  eventName: string | null
  startsOn: string | null
}

/**
 * C04: "Share Raven's link where your people are."
 *
 * Facebook groups and group texts come FIRST, because Hex said on 2026-12-05 that those are the
 * two channels a leader actually uses. The rest follow.
 */
/**
 * A date a person reads, not an ISO string.
 *
 * "We play 2026-12-12" in a Facebook post looks like a machine wrote it, and the leader is the
 * one whose name is on the post.
 */
function readableDate(iso: string | null): string | null {
  if (!iso) return null
  const d = new Date(`${iso}T00:00:00`)
  if (Number.isNaN(d.getTime())) return null
  return d.toLocaleDateString('en-US', { weekday: 'long', month: 'long', day: 'numeric' })
}

export function ShareRow({ url, sideName, eventName, startsOn }: Props) {
  const [copied, setCopied] = useState<string | null>(null)
  const playsOn = readableDate(startsOn)

  /* READY TO PASTE, not a hint. A leader opens their group, pastes, and sends. The link goes
     LAST so the preview card attaches to the end of the post, which is where every platform
     looks for it. */
  const post = [
    `${sideName} is recruiting${eventName ? ` for ${eventName}` : ''}.`,
    playsOn ? `We play ${playsOn}.` : null,
    'Claim your name from the list, or join as new:',
    url,
  ]
    .filter(Boolean)
    .join('\n')

  /* A group text has no preview card and people read it on a phone, so it is one short line. */
  const text = `${sideName} is recruiting${eventName ? ` for ${eventName}` : ''}. Join: ${url}`

  async function copyThis(what: string, value: string) {
    try {
      await navigator.clipboard.writeText(value)
      setCopied(what)
      window.setTimeout(() => { setCopied(null) }, 2000)
    } catch {
      /* Clipboard access is refused in some in-app browsers, which is exactly where a leader
         shares from. Select the text so they can copy it themselves rather than leave them
         with a button that silently does nothing. */
      const box = document.getElementById(`share-${what}`) as HTMLTextAreaElement | null
      box?.focus()
      box?.select()
      setCopied(null)
    }
  }

  async function shareByText() {
    /* The Web Share API opens the phone's own sheet, which is how a group text is really sent.
       A desktop browser has no sheet, so fall back to an sms: link. */
    if (navigator.share) {
      try {
        await navigator.share({ text })
        return
      } catch {
        /* The person closed the sheet. That is not a failure and must not show an error. */
        return
      }
    }
    window.location.href = `sms:?&body=${encodeURIComponent(text)}`
  }

  return (
    <div className="flex flex-col gap-2" data-testid="share-row">
      <p className="text-[13px] text-muted">Share to</p>
      <div className="flex flex-wrap gap-2">
        <button
          type="button"
          data-testid="share-facebook"
          onClick={() => void copyThis('facebook', post)}
          className="inline-flex min-h-11 items-center rounded-full border border-link px-3 py-1.5 md:min-h-8 text-[13px] text-link hover:bg-raised"
        >
          {copied === 'facebook' ? 'Copied. Paste it in your group' : 'Facebook group'}
        </button>
        <button
          type="button"
          data-testid="share-text"
          onClick={() => void shareByText()}
          className="inline-flex min-h-11 items-center rounded-full border border-link px-3 py-1.5 md:min-h-8 text-[13px] text-link hover:bg-raised"
        >
          Group text
        </button>
        <button
          type="button"
          data-testid="share-copy"
          onClick={() => void copyThis('link', url)}
          className="inline-flex min-h-11 items-center rounded-full border border-line px-3 py-1.5 md:min-h-8 text-[13px] text-fg hover:bg-raised"
        >
          {copied === 'link' ? 'Copied' : 'Copy link'}
        </button>
      </div>

      {/* The post text itself, so a leader can read it before they send it, and so a refused
          clipboard still leaves them something to select. */}
      <textarea
        id="share-facebook"
        data-testid="share-post-text"
        readOnly
        value={post}
        rows={4}
        /* GROWS TO FIT. At phone width the post wraps to six lines and a four row box clipped the
           last one, which is the link: the one line a leader most needs to see before sending. */
        className="field-sizing-content w-full rounded-chip border border-line bg-raised px-3 py-2 font-mono text-[12px] text-muted"
      />
      <p className="text-[13px] text-muted">
        Each player claims their name from your list, or joins as new.
      </p>
    </div>
  )
}

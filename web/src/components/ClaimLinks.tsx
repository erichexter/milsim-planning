import { useState } from 'react'
import { Check, Copy, Download } from 'lucide-react'
import { Button, Card, Note } from '@/components/ui'
import { claimLinksText, claimUrl, downloadClaimLinks, type ClaimLinkItem } from '@/lib/claimLinks'

/**
 * The personal claim links, with copy one, copy all and download (#1228).
 *
 * The links are shown here and nowhere else: the server keeps only a hash. The note says so, because
 * a leader who closes this page can still make a new link per place, but cannot read the old one.
 */
export function ClaimLinks({ links, title = 'Claim links' }: { links: ClaimLinkItem[]; title?: string }) {
  const [copied, setCopied] = useState<string | null>(null)
  const [failed, setFailed] = useState(false)

  async function copy(text: string, what: string) {
    try {
      await navigator.clipboard.writeText(text)
      setFailed(false)
      setCopied(what)
      setTimeout(() => setCopied(null), 2000)
    } catch {
      /* Some app views refuse the clipboard. Say so: the links are also selectable, and the file works. */
      setFailed(true)
    }
  }

  if (links.length === 0) return null

  return (
    <Card data-testid="claim-links" className="mt-4 flex flex-col gap-3 p-5">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h3 className="m-0 text-[15px] font-semibold">{title} ({links.length})</h3>
        <div className="flex flex-wrap gap-2">
          <Button onClick={() => copy(claimLinksText(links), 'all')}>
            {copied === 'all' ? <Check size={15} aria-hidden /> : <Copy size={15} aria-hidden />} Copy all
          </Button>
          <Button variant="ghost" onClick={() => downloadClaimLinks(links)}>
            <Download size={15} aria-hidden /> Download
          </Button>
        </div>
      </div>
      <p className="m-0 text-[13px] text-muted">
        Message each person their own link. A link works for one person and then stops.
      </p>
      <ul className="m-0 flex list-none flex-col gap-1 p-0">
        {links.map((l) => (
          <li key={l.token} className="flex flex-wrap items-center justify-between gap-2 border-b border-line py-2 last:border-0">
            <span className="min-w-0 text-[14px]">
              <span className="font-medium">{l.name}</span>{' '}
              <span className="break-all text-[12.5px] text-muted">{claimUrl(l.token)}</span>
            </span>
            <button type="button" className="inline-flex min-h-11 items-center px-2 text-[13.5px] font-semibold text-link md:min-h-8"
                    aria-label={`Copy the link for ${l.name}`}
                    onClick={() => copy(claimUrl(l.token), l.token)}>
              {copied === l.token ? 'Copied' : 'Copy'}
            </button>
          </li>
        ))}
      </ul>
      {failed && <Note tone="warn">The clipboard is blocked here. Select the links, or use Download.</Note>}
      <Note tone="info">
        These links show once. If you close this page, make a new link for a place on Places to claim.
      </Note>
    </Card>
  )
}

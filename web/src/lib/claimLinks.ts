/**
 * Personal claim links (#1228, review M3).
 *
 * The server shows each token ONCE, in the import reply, and stores only its hash. So the browser
 * builds the full link here and is the only place that holds it.
 */
export interface ClaimLinkItem {
  name: string
  token: string
}

/** The link to message to one person. `/plan` is the app's base path, as in the join link. */
export function claimUrl(token: string, origin = window.location.origin): string {
  return `${origin}/plan/claim/${encodeURIComponent(token)}`
}

/** One line per person: name, a tab, the link. Pastes into a sheet or a message as it is. */
export function claimLinksText(links: ClaimLinkItem[], origin?: string): string {
  return links.map((l) => `${l.name}\t${claimUrl(l.token, origin)}`).join('\n') + '\n'
}

/** Save the links as a text file. Nothing is sent anywhere. */
export function downloadClaimLinks(links: ClaimLinkItem[], fileName = 'claim-links.txt'): void {
  const url = URL.createObjectURL(new Blob([claimLinksText(links)], { type: 'text/plain' }))
  const a = document.createElement('a')
  a.href = url
  a.download = fileName
  document.body.appendChild(a)
  a.click()
  a.remove()
  URL.revokeObjectURL(url)
}

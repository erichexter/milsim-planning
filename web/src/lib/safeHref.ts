/** Which links the briefing may render. `javascript:` and `data:` are never links (B01, #1023). */
const SAFE_SCHEMES = ['http:', 'https:', 'mailto:']

/** The URL when it is safe to link to, else null. `javascript:` and `data:` are never links. */
export function safeHref(raw: string): string | null {
  const url = raw.trim()
  if (!url) return null
  // Relative links and anchors have no scheme and stay inside the app.
  if (/^[/#]/.test(url) && !url.startsWith('//')) return url
  try {
    const parsed = new URL(url)
    return SAFE_SCHEMES.includes(parsed.protocol) ? parsed.href : null
  } catch {
    return null
  }
}

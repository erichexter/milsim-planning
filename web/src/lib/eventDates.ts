const longDay = (iso: string) => new Date(iso + 'T00:00:00')

/** "Dec 12–13, 2026", the same shape the Overview writes. Empty when the event has no date. */
export function eventDates(startsOn: string | null, endsOn: string | null): string {
  if (!startsOn) return ''
  const s = longDay(startsOn)
  const start = s.toLocaleDateString('en-US', { month: 'short', day: 'numeric' })
  if (endsOn && endsOn !== startsOn) {
    const e = longDay(endsOn)
    const end = e.toLocaleDateString('en-US', { month: 'short', day: 'numeric' })
    return `${start}–${e.getMonth() === s.getMonth() ? end.replace(/^\w+ /, '') : end}, ${s.getFullYear()}`
  }
  return `${start}, ${s.getFullYear()}`
}

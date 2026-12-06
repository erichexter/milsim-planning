/**
 * Guessing the time zone from the field (#993, board C01: "Time zone: Central, from the field").
 *
 * This is a GUESS from the text the leader typed, and the board puts a "Change" link beside it for
 * exactly that reason. A field name is not an address, and a wrong zone moves every time on the
 * plan, so the leader must always be able to overrule it.
 */
export interface TimeZoneGuess {
  id: string
  label: string
  /** True when the guess came from the field text, false when it is only the browser's zone. */
  fromField: boolean
}

const ZONES: { id: string; label: string }[] = [
  { id: 'America/New_York', label: 'Eastern' },
  { id: 'America/Chicago', label: 'Central' },
  { id: 'America/Denver', label: 'Mountain' },
  { id: 'America/Phoenix', label: 'Mountain, no daylight saving' },
  { id: 'America/Los_Angeles', label: 'Pacific' },
  { id: 'America/Anchorage', label: 'Alaska' },
  { id: 'Pacific/Honolulu', label: 'Hawaii' },
]

/** US state and territory codes, to the zone most of that state keeps. */
const STATE_ZONE: Record<string, string> = {
  AL: 'America/Chicago', AK: 'America/Anchorage', AZ: 'America/Phoenix', AR: 'America/Chicago',
  CA: 'America/Los_Angeles', CO: 'America/Denver', CT: 'America/New_York', DE: 'America/New_York',
  DC: 'America/New_York', FL: 'America/New_York', GA: 'America/New_York', HI: 'Pacific/Honolulu',
  ID: 'America/Denver', IL: 'America/Chicago', IN: 'America/New_York', IA: 'America/Chicago',
  KS: 'America/Chicago', KY: 'America/New_York', LA: 'America/Chicago', ME: 'America/New_York',
  MD: 'America/New_York', MA: 'America/New_York', MI: 'America/New_York', MN: 'America/Chicago',
  MS: 'America/Chicago', MO: 'America/Chicago', MT: 'America/Denver', NE: 'America/Chicago',
  NV: 'America/Los_Angeles', NH: 'America/New_York', NJ: 'America/New_York', NM: 'America/Denver',
  NY: 'America/New_York', NC: 'America/New_York', ND: 'America/Chicago', OH: 'America/New_York',
  OK: 'America/Chicago', OR: 'America/Los_Angeles', PA: 'America/New_York', RI: 'America/New_York',
  SC: 'America/New_York', SD: 'America/Chicago', TN: 'America/Chicago', TX: 'America/Chicago',
  UT: 'America/Denver', VT: 'America/New_York', VA: 'America/New_York', WA: 'America/Los_Angeles',
  WV: 'America/New_York', WI: 'America/Chicago', WY: 'America/Denver', PR: 'America/Puerto_Rico',
}

export const ZONE_CHOICES = ZONES

export function zoneLabel(id: string): string {
  return ZONES.find((z) => z.id === id)?.label ?? id
}

/**
 * The zone for a field like "Kestrel Ranch, Dripping Springs, TX".
 *
 * It reads the LAST two-letter token, because that is where a US address puts the state. It
 * deliberately does not try to parse the whole address: a wrong guess that looks authoritative is
 * worse than one the leader is invited to check.
 */
export function guessZone(fieldName: string, browserZone?: string): TimeZoneGuess {
  const tokens = fieldName.toUpperCase().match(/\b[A-Z]{2}\b/g)
  const state = tokens?.[tokens.length - 1]
  const fromState = state ? STATE_ZONE[state] : undefined

  if (fromState) return { id: fromState, label: zoneLabel(fromState), fromField: true }

  const fallback = browserZone || guessBrowserZone()
  return { id: fallback, label: zoneLabel(fallback), fromField: false }
}

function guessBrowserZone(): string {
  try {
    return Intl.DateTimeFormat().resolvedOptions().timeZone || 'America/Chicago'
  } catch {
    return 'America/Chicago'
  }
}

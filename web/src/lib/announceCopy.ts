/* The two copies of an announcement a leader pastes by hand (#1035).
 *
 * Hex, 2026-12-05: Facebook groups and group texts are the main channels. So every announcement
 * comes out in two forms: one for a Facebook group post, and a short one for a group text.
 *
 * NOTHING PRIVATE GOES IN. Each copy carries the subject, the message and a link to the plan's
 * page, and nothing else. No roster, no addresses, no names: the copy is pasted into a group that
 * outsiders can read, and the plan page behind the link checks who is asking. */

export interface CopySource {
  subject: string
  body: string
  sideName: string
  /** The plan's page, for "read more" and for anybody who missed the email. */
  link: string
}

/* GSM 03.38, the 7-bit SMS alphabet. Text that stays inside it fits 160 characters in one SMS and
 * 153 in each part of a longer one. ONE character outside it (an emoji, a curly quote, an em dash)
 * switches the whole message to UCS-2: 70 and 67. That is the usual reason a "short" text costs
 * four messages, so the copy is written in plain characters on purpose. */
const GSM_BASIC =
  '@£$¥èéùìòÇ\nØø\rÅåΔ_ΦΓΛΩΠΨΣΘΞÆæßÉ !"#¤%&\'()*+,-./0123456789:;<=>?¡ABCDEFGHIJKLMNOPQRSTUVWXYZÄÖÑÜ§¿abcdefghijklmnopqrstuvwxyzäöñüà'
/** These cost two septets each: an escape, then the character. */
const GSM_EXTENDED = '^{}\\[~]|€\f'

export interface SmsSize {
  /** "gsm7" fits 160 / 153 per part; "ucs2" fits 70 / 67. */
  encoding: 'gsm7' | 'ucs2'
  /** Septets for GSM-7, UTF-16 code units for UCS-2. */
  units: number
  segments: number
}

export function smsSize(text: string): SmsSize {
  let septets = 0
  let gsm = true
  for (const ch of text) {
    if (GSM_BASIC.includes(ch)) septets += 1
    else if (GSM_EXTENDED.includes(ch)) septets += 2
    else {
      gsm = false
      break
    }
  }
  if (gsm) return { encoding: 'gsm7', units: septets, segments: septets <= 160 ? 1 : Math.ceil(septets / 153) }
  const units = text.length // UTF-16 code units; an emoji is two
  return { encoding: 'ucs2', units, segments: units <= 70 ? 1 : Math.ceil(units / 67) }
}

/** Typographic characters a phone keyboard or a paste brings in, swapped for their plain twins so one dash does not quadruple the cost. */
export function plainForSms(text: string): string {
  return text
    .replace(/[\u2018\u2019\u201A\u2032]/g, "'")
    .replace(/[\u201C\u201D\u201E\u2033]/g, '"')
    .replace(/[\u2013\u2014\u2212]/g, '-')
    .replace(/\u2026/g, '...')
    .replace(/[\u00A0\u2007\u202F]/g, ' ')
}

/** The Facebook group post: the whole message, with the side's name and the link. */
export function facebookCopy(s: CopySource): string {
  return `${s.subject.trim()}\n\n${s.body.trim()}\n\n- ${s.sideName}\n${s.link}`
}

export interface GroupTextCopy {
  text: string
  size: SmsSize
  /** True when the message was cut to fit two texts; the link carries the rest. */
  shortened: boolean
  /** True when even the shortest form is over two texts, so the page must say so. */
  longer: boolean
}

/** Two SMS parts is the target (#1035): one long text on most phones, and cheap on every plan. */
export const MAX_SEGMENTS = 2

/**
 * The group text: the subject and the message in plain characters, then the link. When that is
 * over two texts, the message is cut at a word and the link says where the rest is. When even
 * the subject and the link are over two texts, it is marked longer rather than cut further.
 */
export function groupTextCopy(s: CopySource): GroupTextCopy {
  const subject = plainForSms(s.subject.trim())
  const body = plainForSms(s.body.trim()).replace(/\s*\n\s*/g, ' ')
  const full = `${subject}: ${body}\n${s.link}`
  const fullSize = smsSize(full)
  if (fullSize.segments <= MAX_SEGMENTS) return { text: full, size: fullSize, shortened: false, longer: false }

  const tail = `... More: ${s.link}`
  const words = body.split(' ')
  // Drop words from the end until it fits. A roster announcement is a few hundred characters at
  // most, so a linear walk back is fine and keeps the cut on a word boundary.
  for (let n = words.length - 1; n >= 0; n--) {
    const text = `${subject}: ${words.slice(0, n).join(' ')}${tail}`.replace(': ...', '...')
    const size = smsSize(text)
    if (size.segments <= MAX_SEGMENTS) return { text, size, shortened: true, longer: false }
  }
  const bare = `${subject}${tail}`
  return { text: bare, size: smsSize(bare), shortened: true, longer: smsSize(bare).segments > MAX_SEGMENTS }
}

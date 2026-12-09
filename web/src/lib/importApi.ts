import { post, upload } from '@/lib/api'

/**
 * The import preview, as the Planning API sends it (#1001).
 *
 * These names mirror `MilsimPlanning.Import.ImportPreview` field for field. The enums travel as
 * STRINGS, not numbers: a mapping dropdown whose values are 0..11 reads nothing like the screen it
 * draws, and a reordered enum would silently re-map every column in every saved override.
 */
export type SourceKind =
  | 'Unknown' | 'TicketExport' | 'GoogleForm' | 'DelimitedText' | 'PastedNames' | 'DiscordList'

export type RosterField =
  | 'DoNotImport' | 'Name' | 'Email' | 'Callsign' | 'Team' | 'Side'
  | 'DiscordName' | 'TicketNumber' | 'TicketType' | 'Phone' | 'BuyerName' | 'BuyerEmail'

export type MatchConfidence = 'None' | 'Low' | 'Medium' | 'High'

export type RowIssueKind =
  | 'DuplicateCallsign' | 'UnstorableCallsign' | 'NothingToKeep' | 'MissingName'
  | 'TeamLabelTooLong' | 'NotAnEmail' | 'MergedRepeat' | 'LockedColumn' | 'FileWarning'

export interface ColumnMapping {
  index: number
  sourceColumn: string
  field: RosterField
  confidence: MatchConfidence
  exampleValues: string[]
  isOverride: boolean
  /** Payment or private details. The screen shows it locked, and the server refuses an override. */
  isLocked: boolean
}

export interface RowIssue {
  kind: RowIssueKind
  /** The row number in the leader's own file, which is not its position in the list. */
  sourceRow: number
  message: string
  suggestion: string | null
  stillImported: boolean
}

export interface PlayerRow {
  name: string | null
  email: string | null
  callsign: string | null
  discordName: string | null
  team: string | null
  ticketType: string | null
  ticketNumber: string | null
  phone: string | null
  /** Who paid. Shown to the leader, never used as this player's identity. */
  buyerEmail: string | null
  sourceRows: number[]
  isPlaceToClaim: boolean
  issues: RowIssue[]
}

export interface ImportSummary {
  newPlayers: number
  updatesAndMergedRepeats: number
  callsignsToFix: number
  errors: number
  sourceRowCount: number
  afterSideFilter: number
  withEmail: number
  /** Players this import would add who have an address: what the email box offers to mail. */
  newWithEmail: number
  placesToClaim: number
}

export interface ImportPreview {
  sourceKind: SourceKind
  columns: ColumnMapping[]
  players: PlayerRow[]
  issues: RowIssue[]
  summary: ImportSummary
  fileName: string | null
  fatalMessage: string | null
  isFatal: boolean
  /**
   * Open places already on the side that this import names again (#1147, board C03d). The commit
   * skips them unless the leader picks "Add them anyway".
   */
  alreadyOnList: string[]
}

export interface ImportResult {
  added: number
  updated: number
  placesToClaim: number
  links: { name: string; token: string }[]
  /** 0 unless the leader ticked the box. */
  emailed: number
  /** Names the import did not add again, because they were already open places (#1147). */
  skipped: string[]
}

/** The roster fields a leader can pick on "Match columns", in the order the board lists them. */
export const FIELD_CHOICES: { value: RosterField; label: string }[] = [
  { value: 'Name', label: 'Name' },
  { value: 'Email', label: 'Email' },
  { value: 'Callsign', label: 'Callsign' },
  { value: 'Team', label: 'Team' },
  { value: 'Side', label: 'Side filter' },
  { value: 'DiscordName', label: 'Name on Facebook or Discord' },
  { value: 'TicketNumber', label: 'Ticket number' },
  { value: 'TicketType', label: 'Ticket type' },
  { value: 'Phone', label: 'Phone' },
  { value: 'BuyerName', label: 'Who paid' },
  { value: 'BuyerEmail', label: 'Email of who paid' },
  { value: 'DoNotImport', label: 'Do not import' },
]

export function fieldLabel(field: RosterField): string {
  return FIELD_CHOICES.find((c) => c.value === field)?.label ?? 'Do not import'
}

/** The two fields an import cannot do without, and the one it can. Board R03 marks both. */
export function requiredness(field: RosterField): 'required' | 'optional' | null {
  if (field === 'Name') return 'required'
  if (field === 'Email') return 'optional'
  return null
}

export type Overrides = Record<number, RosterField>

function query(allSides: boolean): string {
  return allSides ? '?allSides=true' : ''
}

/**
 * Preview an uploaded file. Writes nothing.
 *
 * The FILE is sent again with the leader's column choices rather than the preview it produced. The
 * rows a preview was built from never leave the server: a ticket export carries card digits and a
 * billing address, and a preview the browser could replay would have to hold them first.
 */
export function previewFile(
  planId: string, file: File, overrides: Overrides, allSides: boolean,
): Promise<ImportPreview> {
  const form = new FormData()
  form.append('file', file, file.name)
  if (Object.keys(overrides).length > 0) form.append('overrides', JSON.stringify(overrides))
  return upload<ImportPreview>(`/plans/${planId}/import/preview${query(allSides)}`, form)
}

/** Preview pasted names. Writes nothing. */
export function previewText(
  planId: string, text: string, overrides: Overrides, allSides: boolean,
): Promise<ImportPreview> {
  return post<ImportPreview>(`/plans/${planId}/import/preview-text${query(allSides)}`, {
    text,
    overrides: Object.keys(overrides).length > 0 ? overrides : null,
  })
}

/**
 * Write the previewed import to the roster.
 *
 * `email` is false unless the leader ticked the box, and the boards draw it unticked. Nobody is
 * emailed by an import that was not asked to email anybody.
 */
export function commitImport(
  planId: string, preview: ImportPreview, email: boolean, addAlreadyListed = false,
): Promise<ImportResult> {
  /* addAlreadyListed is "Add them anyway" on C03d. False by default: the server then skips every
     name that is already an open place, which is the board's default too. */
  const q = new URLSearchParams()
  if (email) q.set('email', 'true')
  if (addAlreadyListed) q.set('addAlreadyListed', 'true')
  const qs = q.toString()
  return post<ImportResult>(`/plans/${planId}/import/commit${qs ? `?${qs}` : ''}`, preview)
}

/**
 * How many rows of this preview the server will skip for C03d: rows that would become places
 * and whose name matches one in `alreadyOnList`. The match is the server's rule, trim the ends
 * and fold the case, so the count on the screen is the count the commit skips.
 */
export function alreadyListedRows(preview: ImportPreview): number {
  const listed = new Set((preview.alreadyOnList ?? []).map((n) => n.trim().toUpperCase()))
  if (listed.size === 0) return 0
  return preview.players.filter(
    (p) => p.isPlaceToClaim && p.name && listed.has(p.name.trim().toUpperCase()),
  ).length
}

/** Rows the side filter threw away, or null when nothing was filtered. */
export function filteredOut(preview: ImportPreview): number | null {
  const { sourceRowCount, afterSideFilter } = preview.summary
  if (afterSideFilter >= sourceRowCount) return null
  return sourceRowCount - afterSideFilter
}

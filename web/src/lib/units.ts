/*
 * The squad-size cap. Faction settings will carry a per-plan size (#1010); until the API returns one,
 * the Units pages use the board's 10. It drives two things only: a squad at or over the cap shows the
 * WORD "full" (not amber alone, ADVERSARIAL-REVIEW-2 item 25), and the builder refuses a drop into it.
 * The server does not cap a squad, so a larger seeded squad still renders; it just reads "11/10".
 */
export const SQUAD_SIZE = 10

// The members of the one game the fake Tracking answers for (G05, G06). Kept apart from server.mjs so a test can import it.
//
// Four people are the G05 board's: two squad leaders signed in, one not. The fifth, Al Diaz (WREN), is G06's field move
// (#1219). The dev seed's "changes" state (DevGameDayController.SeedChanges) records WREN as sent into another squad
// than the plan has now. For the amber "moved in Tracking" row, Tracking must hold WREN in a THIRD unit: neither where
// the last send put him nor where Planning wants him. So the unit here is 1-3 Saber, which is neither 1-1 Viper (the plan)
// nor 1-2 Dagger (the saved record). If the seed changes, change this too; web/src/test/fakeTrackingGame.test.ts checks it.
export const PLATOON = '1st Platoon “Hammer”'
export const FIELD_MOVE = { email: 'al.diaz@example.com', callsign: 'WREN', unit: `${PLATOON}/1-3 Saber` }

export function gameMembers() {
  const m = (wireId, email, callsign, checkedIn, unit = null) => ({
    wireId, email, emailHidden: false, callsign, unit, kind: 'Player', unitWireId: null, role: 'Player', platoonColor: null,
    keyed: true, revoked: false, canSign: true, signedUp: true, checkedIn, keyIssuedAt: null, invitedAt: null,
  })
  return [
    m(10, 'dana.ruiz@example.com', 'VIPER', true), m(11, 'ed.cole@example.com', 'SHADE', true),
    m(12, 'mia.cruz@example.com', 'JUNO', true), m(13, 'ray.wu@example.com', 'ORCA', false),
    m(14, FIELD_MOVE.email, FIELD_MOVE.callsign, true, FIELD_MOVE.unit),
  ]
}

// Mirrors what today's Tracking web does with the shared session: read fc_token, and on sign-out remove
// only fc_token (TRW/api.ts setToken(null)). Planning must treat a leftover fc_refresh as signed out.
const state = document.getElementById('state')
const token = localStorage.getItem('fc_token')
if (!token) {
  state.textContent = 'Signed out.'
} else {
  fetch('/airsoft-api/me', { headers: { Authorization: 'Bearer ' + token } })
    .then((r) => (r.ok ? r.json() : null))
    .then((me) => { state.textContent = me ? 'Signed in as ' + me.email : 'Session expired.' })
}
document.getElementById('signout').addEventListener('click', () => {
  localStorage.removeItem('fc_token')
  state.textContent = 'Signed out.'
})

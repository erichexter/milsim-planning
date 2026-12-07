/* VENDORED from erichexter/airsoft-app@10db35a (10db35ac4af13f4dfe63051d8d21a9db4ebb96a0): apps/web/src/pages/BaseLayerPanel.tsx
 * Copied for Planning's map editor (#1028) until Tracking publishes it as a package (#1045, #1046).
 * Every change for Planning is marked PLANNING CHANGE; everything else is Tracking's code as it was.
 * Do not fix things here: fix them in airsoft-app, then copy again. */
import { type ReactNode, useEffect, useRef, useState } from 'react'; // PLANNING CHANGE: type-only imports
import { api, type EventBasemap } from './api';
import {
  type BasemapErrors, type BasemapField, type BasemapForm, parseZoom, probeTileUrl, probeZoom, problemCount, summaryLine,
  urlHasKey, validateBasemapForm, NAME_MAX, ATTRIBUTION_MAX,
} from '@erichexter/map-editor/map/eventBasemapForm'; // PLANNING CHANGE: from the package, same file

const DOCS_URL = 'https://hexception.com/apps/blufor/docs/base-layer';
const EMPTY_FORM: BasemapForm = { tileUrl: '', name: '', attribution: '', minZoom: '0', maxZoom: '18' };

type TestResult =
  | { state: 'idle' }
  | { state: 'loading'; url: string; z: number; where: string }
  | { state: 'ok'; url: string; z: number; where: string }
  | { state: 'fail'; url?: string; z?: number; message: string };

interface Props {
  eventId: string | undefined;
  saved: EventBasemap | null;
  /** The point Test URL loads a tile for, as [lng, lat]: the AO center, else the map center. */
  probePoint: () => { lngLat: [number, number]; label: string } | null;
  /** Panel chrome from the Editor (collapse state), with a status badge for the header. */
  panelClass: string;
  head: (badge?: ReactNode) => ReactNode;
  onSaved: (b: EventBasemap | null) => void;
  onRemoved: () => void;
}

const formOf = (b: EventBasemap): BasemapForm => ({
  tileUrl: b.tileUrl, name: b.name, attribution: b.attribution, minZoom: String(b.minZoom), maxZoom: String(b.maxZoom),
});

// The server's 400 body is {"error": "..."}; show the sentence, not the JSON.
function apiMessage(e: unknown): string {
  const m = e instanceof Error ? e.message : String(e);
  try { return (JSON.parse(m) as { error?: string }).error ?? m; } catch { return m; }
}

function when(iso: string | null | undefined): string {
  if (!iso) return '';
  const d = new Date(iso);
  return isFinite(d.getTime())
    ? d.toLocaleString(undefined, { month: 'short', day: 'numeric', year: 'numeric', hour: 'numeric', minute: '2-digit' })
    : '';
}

/** Loads one tile as an image (what the phones do: no CORS needed) and, on failure, tries for a status. */
function loadTile(url: string): Promise<string | null> {
  return new Promise((resolve) => {
    const img = new Image();
    const timer = window.setTimeout(() => { img.src = ''; resolve('The tile server did not answer in 10 seconds.'); }, 10_000);
    img.onload = () => { window.clearTimeout(timer); resolve(null); };
    img.onerror = async () => {
      window.clearTimeout(timer);
      try {
        const r = await fetch(url, { mode: 'cors', cache: 'no-store' });
        resolve(r.ok ? 'The server answered, but not with an image.' : `The tile server answered HTTP ${r.status}.`);
      } catch {
        resolve('The tile server did not answer, or the address is wrong.');
      }
    };
    img.src = url;
  });
}

/**
 * Editor → Base layer (boards W01–W04): the owner's own imagery, the "Event map". Empty state, then the
 * form (URL first, the key note under it, inline checks that match the API), Test URL, and a saved
 * summary with Edit and a confirmed Remove.
 */
export default function BaseLayerPanel({ eventId, saved, probePoint, panelClass, head, onSaved, onRemoved }: Props) {
  const [editing, setEditing] = useState(false);
  const [form, setForm] = useState<BasemapForm>(EMPTY_FORM);
  const [attested, setAttested] = useState(false);
  const [touched, setTouched] = useState<Partial<Record<BasemapField, boolean>>>({});
  const [submitted, setSubmitted] = useState(false);
  const [busy, setBusy] = useState(false);
  const [serverError, setServerError] = useState('');
  const [justSaved, setJustSaved] = useState(false);
  const [confirmRemove, setConfirmRemove] = useState(false);
  const [test, setTest] = useState<TestResult>({ state: 'idle' });
  // The panel's top: the summary (or the Saved note) is drawn there, so bring it into view after Save.
  const topRef = useRef<HTMLDivElement>(null);
  const showTop = () => window.requestAnimationFrame(() => topRef.current?.scrollIntoView({ block: 'start', behavior: 'smooth' }));

  const errors: BasemapErrors = validateBasemapForm(form, attested);
  const shown = (f: BasemapField) => (submitted || touched[f] ? errors[f] : undefined);
  const touch = (f: BasemapField) => setTouched((t) => ({ ...t, [f]: true }));
  const hasKey = urlHasKey(form.tileUrl);

  const runTest = async (template: string, minZoom: number, maxZoom: number) => {
    const p = probePoint();
    if (!p) { setTest({ state: 'fail', message: 'Draw the AO boundary first, or move the map to the field.' }); return; }
    const z = probeZoom(minZoom, maxZoom);
    const url = probeTileUrl(template, p.lngLat[1], p.lngLat[0], z);
    setTest({ state: 'loading', url, z, where: p.label });
    const problem = await loadTile(url);
    setTest(problem ? { state: 'fail', url, z, message: problem } : { state: 'ok', url, z, where: p.label });
  };

  // The saved summary shows a live tile, so test the saved template once per template.
  const savedKey = saved ? `${saved.tileUrl}|${saved.minZoom}|${saved.maxZoom}` : '';
  useEffect(() => {
    if (saved && !editing) void runTest(saved.tileUrl, saved.minZoom, saved.maxZoom);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [savedKey, editing]);

  const startEdit = () => {
    setForm(saved ? formOf(saved) : EMPTY_FORM);
    setAttested(false); setTouched({}); setSubmitted(false); setServerError(''); setJustSaved(false);
    setTest({ state: 'idle' }); setEditing(true);
  };
  const cancelEdit = () => { setEditing(false); setServerError(''); setTest({ state: 'idle' }); };

  const testForm = () => {
    touch('tileUrl');
    const lo = parseZoom(form.minZoom), hi = parseZoom(form.maxZoom);
    if (errors.tileUrl) { setTest({ state: 'fail', message: 'Fix the tile URL first.' }); return; }
    void runTest(form.tileUrl, lo ?? 0, hi ?? 22);
  };

  const save = async () => {
    setSubmitted(true); setServerError('');
    if (problemCount(errors) > 0 || !eventId) { showTop(); return; }
    setBusy(true);
    try {
      const cfg = await api.putBasemap(eventId, {
        tileUrl: form.tileUrl.trim(), name: form.name.trim(), attribution: form.attribution.trim(),
        minZoom: parseZoom(form.minZoom)!, maxZoom: parseZoom(form.maxZoom)!, attested,
      });
      onSaved(cfg.basemap ?? null);
      setEditing(false); setJustSaved(true); showTop();
    } catch (e) {
      setServerError(apiMessage(e)); showTop();
    } finally { setBusy(false); }
  };

  const remove = async () => {
    if (!eventId) return;
    setBusy(true);
    try {
      await api.putBasemap(eventId, null);
      setConfirmRemove(false); setJustSaved(false); setEditing(false); setTest({ state: 'idle' });
      onRemoved();
    } catch (e) {
      setConfirmRemove(false); setServerError('Event map not removed: ' + apiMessage(e));
    } finally { setBusy(false); }
  };

  const mode = editing ? 'edit' : saved ? 'saved' : 'empty';
  const badge = mode === 'edit' ? <span className="bl-badge warn">Not saved</span>
    : mode === 'saved' ? <span className="bl-badge on">On</span> : undefined;
  const count = problemCount(errors);

  const errs = (list: string[] | undefined) => list?.map((m) => <div key={m} className="bl-err" role="alert">{m}</div>);

  return (
    <div className={panelClass} ref={topRef}>
      {head(badge)}

      {mode === 'empty' && (
        <div className="bl-empty">
          <div className="bl-intro">
            <span className="bl-icon" aria-hidden="true">◈</span>
            <div>
              <b>Bring your own map</b>
              <div className="muted">Use your own tiles for this event: a drone survey of the field, or imagery you license.</div>
            </div>
          </div>
          <p>Every player gets an &ldquo;Event map&rdquo; choice and opens on it. Satellite covers the US only.</p>
          <div className="bl-eyebrow">You need</div>
          <ul className="bl-checks">
            <li>A tile URL with {'{z}'}, {'{x}'} and {'{y}'} (from WebODM, DroneDeploy, MapTiler, ArcGIS)</li>
            <li>The right to show that imagery to your players</li>
          </ul>
          <button className="bl-primary" onClick={startEdit} disabled={!eventId}>+ Add an event map</button>
          <a className="bl-link" href={DOCS_URL} target="_blank" rel="noreferrer">How to get a tile URL →</a>
          {serverError && <div className="bl-err">{serverError}</div>}
        </div>
      )}

      {mode === 'edit' && (
        <form className="bl-form" noValidate onSubmit={(e) => { e.preventDefault(); void save(); }}>
          {submitted && count > 0 && (
            <div className="bl-callout err" role="alert"><span aria-hidden="true">⚠</span><div>{summaryLine(count)}</div></div>
          )}
          {serverError && (
            <div className="bl-callout err" role="alert"><span aria-hidden="true">⚠</span><div>Not saved: {serverError}. Nothing changed for your players.</div></div>
          )}

          <label>Tile URL
            <input className={'mono' + (shown('tileUrl') ? ' invalid' : '')} placeholder="https://host/path/{z}/{x}/{y}.png"
              value={form.tileUrl} spellCheck={false} autoComplete="off"
              onChange={(e) => setForm({ ...form, tileUrl: e.target.value })} onBlur={() => touch('tileUrl')} /></label>
          {shown('tileUrl') ? errs(shown('tileUrl'))
            : <div className="bl-hint">https only. Must contain {'{z}'}, {'{x}'} and {'{y}'}. {'{s}'} is optional.</div>}
          {hasKey && (
            <div className="bl-callout warn">
              <span aria-hidden="true">⚿</span>
              <div><b>This URL contains a key</b>
                A key in this URL is visible to every player in this event. Use a key restricted to this use (for
                example, limited to blufor.hexception.com), or a URL without a key.</div>
            </div>
          )}

          <label>Name players see
            <input maxLength={NAME_MAX} placeholder="Event map" value={form.name}
              className={shown('name') ? 'invalid' : ''}
              onChange={(e) => setForm({ ...form, name: e.target.value })} onBlur={() => touch('name')} /></label>
          {errs(shown('name')) ?? <div className="bl-hint">Up to {NAME_MAX} characters. Blank = &ldquo;Event map&rdquo;.</div>}

          <label>Attribution (credit shown on the map)
            <input maxLength={ATTRIBUTION_MAX} placeholder="© Imagery owner" value={form.attribution}
              className={shown('attribution') ? 'invalid' : ''}
              onChange={(e) => setForm({ ...form, attribution: e.target.value })} onBlur={() => touch('attribution')} /></label>
          {errs(shown('attribution')) ?? <div className="bl-hint">Your license may require this text. Every player sees it.</div>}

          <div className="bl-zooms">
            <label>Min zoom
              <input inputMode="numeric" value={form.minZoom} className={shown('zoom') ? 'invalid' : ''}
                onChange={(e) => setForm({ ...form, minZoom: e.target.value })} onBlur={() => touch('zoom')} /></label>
            <label>Max zoom
              <input inputMode="numeric" value={form.maxZoom} className={shown('zoom') ? 'invalid' : ''}
                onChange={(e) => setForm({ ...form, maxZoom: e.target.value })} onBlur={() => touch('zoom')} /></label>
          </div>
          {errs(shown('zoom')) ?? <div className="bl-hint">Max zoom = the deepest level your tiles exist at. Past it, the map enlarges the last tiles.</div>}

          <label className="bl-check">
            <input type="checkbox" checked={attested} className={shown('attested') ? 'invalid' : ''}
              onChange={(e) => { setAttested(e.target.checked); touch('attested'); }} />
            <span><b>I own this imagery or am licensed to use it for this event.</b>
              <span className="bl-hint">You are responsible for the license. BLUFOR removes imagery on a valid takedown request.</span></span>
          </label>
          {errs(shown('attested'))}

          <TestStatus test={test} />

          <div className="bl-actions">
            <button type="button" className="btn-ghost" onClick={testForm} disabled={test.state === 'loading'}>↻ Test URL</button>
            <button type="submit" className="bl-primary" disabled={busy || !eventId}>{busy ? 'Saving…' : 'Save event map'}</button>
          </div>
          <div className="bl-hint">
            {submitted && count > 0
              ? 'Errors show when you leave a field or press Save. Save stays enabled, so pressing it shows what is missing.'
              : 'Saving sends this map to every player in the event.'}
          </div>
          {saved && <button type="button" className="btn-ghost bl-cancel" onClick={cancelEdit}>Cancel</button>}
        </form>
      )}

      {mode === 'saved' && saved && (
        <div className="bl-saved">
          {justSaved && (
            <div className="bl-callout ok"><span aria-hidden="true">✓</span>
              <div>Saved. Every player in this event now gets the Event map and opens on it.</div></div>
          )}
          <div className="bl-summary">
            <div className="bl-thumb">
              {test.state === 'ok' ? <img src={test.url} alt={`Tile of ${saved.name}`} /> : <span>{test.state === 'loading' ? '…' : '?'}</span>}
            </div>
            <div>
              <b>{saved.name}</b>
              <div className="muted">Zoom {saved.minZoom}–{saved.maxZoom}</div>
              <TestStatus test={test} compact />
              <div className={urlHasKey(saved.tileUrl) ? 'bl-warn-text' : 'muted'}>Key in URL: {urlHasKey(saved.tileUrl) ? 'yes' : 'no'}</div>
            </div>
          </div>
          <div className="bl-eyebrow">Tile URL</div>
          <div className="mono bl-url">{saved.tileUrl}</div>
          {saved.attribution && <>
            <div className="bl-eyebrow">Attribution</div>
            <div className="bl-credit">{saved.attribution}</div>
          </>}
          {saved.attestedAt && <div className="bl-hint">Rights confirmed on {when(saved.attestedAt)}</div>}
          <div className="bl-actions">
            <button className="btn-ghost" onClick={startEdit}>Edit</button>
            <button className="btn-danger" onClick={() => setConfirmRemove(true)} disabled={busy}>Remove event map</button>
          </div>
          {serverError && <div className="bl-err">{serverError}</div>}
          <div className="bl-hint">Players who downloaded the map for offline use must download the Event map again after a change.</div>
        </div>
      )}

      {confirmRemove && saved && (
        <div className="modal-backdrop" role="dialog" aria-modal="true" aria-labelledby="bl-remove-title"
          onKeyDown={(e) => { if (e.key === 'Escape') setConfirmRemove(false); }}>
          <div className="modal">
            <h3 id="bl-remove-title">Remove &ldquo;{saved.name}&rdquo;?</h3>
            <p>Every player in this event loses the Event map at once and goes back to Satellite. Satellite covers the US only.</p>
            <div className="modal-actions">
              <button className="btn-ghost" onClick={() => setConfirmRemove(false)} autoFocus>Cancel</button>
              <button className="btn-danger" onClick={() => void remove()} disabled={busy}>{busy ? 'Removing…' : 'Remove event map'}</button>
            </div>
          </div>
        </div>
      )}
    </div>
  );
}

function TestStatus({ test, compact = false }: { test: TestResult; compact?: boolean }) {
  if (test.state === 'idle') return null;
  if (test.state === 'loading') return <div className="muted bl-test">Loading one tile (z{test.z})…</div>;
  if (test.state === 'ok') {
    return (
      <div className="bl-test">
        {!compact && <img className="bl-test-tile" src={test.url} alt="Test tile" />}
        <span className="bl-ok-text">Tile loaded (z{test.z}, {test.where})</span>
      </div>
    );
  }
  return <div className="bl-err" role="alert">Tile did not load{test.z !== undefined ? ` (z${test.z})` : ''}. {test.message}</div>;
}

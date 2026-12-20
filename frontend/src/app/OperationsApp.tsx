import { useEffect, useState } from 'react';
import type { FormEvent } from 'react';

import { api, today, litres } from './operationsApi';
import type { Lookup, Masters, DieselDay } from './operationsApi';
import { Dpr } from './DprEditor';
import { StoredDprs } from './StoredDprs';
const empty: Masters = { companies: [], machines: [], projects: [], locations: [], users: [], persons: [] };
function Options({ items }: { items: Lookup[] }) { return <><option value="">Select…</option>{items.map(i => <option key={i.id} value={i.id}>{i.name}</option>)}</>; }
function Shifts() { return <><option value="MORNING">Morning</option><option value="NIGHT">Evening / Night</option></>; }

export function App() {
  const [page, setPage] = useState('Daily DPR');
  const [masters, setMasters] = useState<Masters>(empty);
  const [error, setError] = useState('');
  const [loading, setLoading] = useState(true);
  async function refresh() {
    setLoading(true); setError('');
    try { setMasters(await api<Masters>('masters')); } catch (e) { setError((e as Error).message); } finally { setLoading(false); }
  }
  useEffect(() => { void refresh(); }, []);
  return <div className="app-shell"><header className="site-header"><div className="site-brand"><div className="brand-mark">RW</div><div className="brand-copy"><strong>RoadWorks</strong><span>Fleet & DPR</span></div></div>
    <nav className="main-navigation" aria-label="Main navigation">{['Daily DPR', 'Diesel', 'Setup', 'Stored DPRs'].map(item => <button key={item} title={item} className={`nav-item ${page === item ? 'active' : ''}`} onClick={() => {
      if (page === item) return;
      if (document.querySelector('[data-dirty="true"]') && !window.confirm('Leave this page and discard unsaved entries?')) return;
      setPage(item);
    }}><span className="nav-dot" />{item}</button>)}</nav><span className="user-pill site-user-pill">Fleet & diesel records</span></header>
    <main className="main-content"><header className="topbar"><div><p className="eyebrow">Construction operations</p><h1>{page}</h1></div></header>
      {error && <div role="alert" className="notice error">{error} <button onClick={() => void refresh()}>Retry connection</button></div>}
      {loading ? <p role="status">Loading companies and vehicles…</p> : !error && <>
        {!masters.users.length && page !== 'Stored DPRs' && <div className="notice">Add a recorder in Setup before saving operational records.</div>}
        {page === 'Daily DPR' && <Dpr m={masters} onMastersChanged={refresh} />}{page === 'Diesel' && <Diesel m={masters} />}{page === 'Setup' && <Setup m={masters} refresh={refresh} />}
        {page === 'Stored DPRs' && <StoredDprs />}
      </>}
    </main></div>;
}

function Diesel({ m }: { m: Masters }) {
  const [date, setDate] = useState(today), [day, setDay] = useState<DieselDay | null>(null), [stock, setStock] = useState<number | null>(null);
  const [machine, setMachine] = useState(m.machines[0]?.id || 0), [shift, setShift] = useState('MORNING'), [quantity, setQuantity] = useState('');
  const [recorder, setRecorder] = useState(m.users[0]?.id || 0), [remarks, setRemarks] = useState(''), [delivery, setDelivery] = useState(''), [supplier, setSupplier] = useState('');
  const [busy, setBusy] = useState(false), [loading, setLoading] = useState(false), [refreshKey, setRefreshKey] = useState(0), [error, setError] = useState(''), [message, setMessage] = useState('');
  const owner = m.companies.find(c => c.id === m.machines.find(v => v.id === machine)?.companyId);
  useEffect(() => {
    const abort = new AbortController(); setLoading(true); setDay(null); setStock(null); setError('');
    Promise.all([api<DieselDay>(`diesel?date=${date}`, 'GET', undefined, abort.signal), api<{ currentStockLitres: number }>('diesel/stock', 'GET', undefined, abort.signal)]).then(([d, s]) => { setDay(d); setStock(s.currentStockLitres); }).catch(e => { if (!abort.signal.aborted) setError(e.message); }).finally(() => { if (!abort.signal.aborted) setLoading(false); });
    return () => abort.abort();
  }, [date, refreshKey]);
  async function save(e: FormEvent, restock: boolean) {
    e.preventDefault(); setBusy(true); setError(''); setMessage('');
    try {
      if (restock) { await api('diesel/restocks', 'POST', { transactionDate: date, quantityLitres: Number(delivery), supplier, createdBy: recorder, remarks: null }); setDelivery(''); setSupplier(''); }
      else { await api('diesel', 'POST', { issueDate: date, machineId: machine, shift: shift || null, quantityLitres: Number(quantity), issuedBy: recorder, remarks }); setQuantity(''); setRemarks(''); }
      setMessage(restock ? 'Diesel delivery saved.' : 'Diesel issue saved.'); setRefreshKey(k => k + 1);
    } catch (e) { setError((e as Error).message); } finally { setBusy(false); }
  }
  return <div data-dirty={Boolean(quantity || delivery || remarks || supplier)}><section className="panel"><h2>Diesel register</h2><p>Daily totals include both own and external vehicles.</p><div className="form-grid">
    <label>Record date<input type="date" required value={date} disabled={busy} onChange={e => { if (e.target.value) { setDate(e.target.value); setMessage(''); } }} /></label><label>Recorded by<select value={recorder || ''} disabled={busy} onChange={e => setRecorder(Number(e.target.value))}><Options items={m.users} /></select></label></div></section>
    {error && <p className="notice error" role="alert">{error} <button onClick={() => setRefreshKey(k => k + 1)}>Reload records</button></p>}{message && <p className="notice" role="status">{message}</p>}{loading && <p role="status">Loading diesel records…</p>}
    <section className="stat-grid">{[['Daily total', day?.totalLitres], ['Morning', day?.morningLitres], ['Evening / Night', day?.nightLitres], ['Available stock (all dates)', stock]].map(([label, value]) => <article className="stat-card" key={String(label)}><span>{label}</span><strong>{value == null ? '—' : `${litres(Number(value))} L`}</strong></article>)}</section>
    {!!day?.unknownLitres && <p className="notice">Shift not specified: {litres(day.unknownLitres)} L (included in daily total).</p>}
    <section className="panel"><h2>Issue diesel to a vehicle</h2><form onSubmit={e => void save(e, false)}><fieldset disabled={busy || loading}><div className="form-grid">
      <label>Vehicle<select required value={machine || ''} onChange={e => setMachine(Number(e.target.value))}><Options items={m.machines.map(v => ({ ...v, name: `${v.name} — ${m.companies.find(c => c.id === v.companyId)?.name || ''}` }))} /></select></label><label>Company name<input readOnly value={owner?.name || ''} /></label>
      <label>Shift<select value={shift} onChange={e => setShift(e.target.value)}><option value="">Not specified (source has daily quantity only)</option><Shifts /></select></label><label>Diesel quantity (litres)<input type="number" min="0.001" max={stock ?? undefined} step="0.001" required value={quantity} onChange={e => setQuantity(e.target.value)} /></label><label>Remarks<input value={remarks} onChange={e => setRemarks(e.target.value)} /></label></div><button className="primary" disabled={!machine || !recorder || !day}>Save diesel issue</button></fieldset></form></section>
    <section className="panel"><div className="section-heading"><h2>Vehicle-wise issues · {date}</h2><span>{day?.issues.length || 0} entries</span></div><div className="table-scroll"><table><thead><tr><th>Vehicle</th><th>Company name</th><th>Ownership</th><th>Shift</th><th>Litres</th><th>Remarks</th></tr></thead><tbody>{day?.issues.map(i => <tr key={i.id}><td>{i.machineName}</td><td>{i.companyName}</td><td>{i.companyType === 'OWN' ? 'Own' : 'External'}</td><td>{i.shift === 'MORNING' ? 'Morning' : i.shift === 'NIGHT' ? 'Evening / Night' : 'Not specified'}</td><td className="numeric">{litres(i.quantityLitres)}</td><td>{i.remarks || '—'}</td></tr>)}</tbody><tfoot><tr><th colSpan={4}>Daily total — all vehicles</th><th className="numeric">{day ? `${litres(day.totalLitres)} L` : '—'}</th><td /></tr></tfoot></table></div>{day?.issues.length === 0 && <p className="empty">No diesel issued on this date.</p>}</section>
    <section className="panel"><h2>Record a diesel delivery</h2><form onSubmit={e => void save(e, true)}><fieldset disabled={busy || loading}><div className="form-grid"><label>Quantity (litres)<input type="number" min="0.001" step="0.001" required value={delivery} onChange={e => setDelivery(e.target.value)} /></label><label>Supplier<input maxLength={200} value={supplier} onChange={e => setSupplier(e.target.value)} /></label></div><p>Delivery date: {date}</p><button disabled={!recorder} className="primary">Save delivery</button></fieldset></form></section></div>;
}

function Setup({ m, refresh }: { m: Masters; refresh: () => Promise<void> }) {
  const [kind, setKind] = useState('companies'), [name, setName] = useState(''), [type, setType] = useState('OWN');
  const [companyId, setCompanyId] = useState(m.companies[0]?.id || 0), [projectId, setProjectId] = useState(m.projects[0]?.id || 0);
  const [busy, setBusy] = useState(false), [error, setError] = useState('');
  async function save(e: FormEvent) {
    e.preventDefault(); setBusy(true); setError('');
    try { await api(`masters/${kind}`, 'POST', { name, type, companyId, projectId }); setName(''); await refresh(); }
    catch (e) { setError((e as Error).message); } finally { setBusy(false); }
  }
  return <><section className="panel"><h2>Register companies and vehicles</h2><p>Create the owning company first, then its vehicles. Add a project and location before entering a DPR.</p>{error && <p role="alert" className="notice error">{error}</p>}
    <form onSubmit={save} data-dirty={Boolean(name)}><fieldset disabled={busy}><div className="form-grid"><label>Record type<select value={kind} onChange={e => { setKind(e.target.value); setType(e.target.value === 'machines' ? 'HOURS' : e.target.value === 'persons' ? 'ENGINEER' : 'OWN'); }}>{[['companies', 'Company'], ['machines', 'Vehicle'], ['projects', 'Project'], ['locations', 'Location'], ['recorders', 'Recorder (no login)'], ['persons', 'Engineer / Supervisor']].map(([v, label]) => <option key={v} value={v}>{label}</option>)}</select></label>
      <label>{kind === 'machines' ? 'Vehicle number / name' : kind === 'locations' ? 'Location (chainage or name)' : 'Name'}<input required maxLength={200} placeholder={kind === 'locations' ? '39+700 or 36 BA' : undefined} value={name} onChange={e => setName(e.target.value)} /></label>
      {kind === 'locations' && <p>Register chainages such as 39+700, or named places such as 36 BA. Add any number of points or sections in each DPR entry; choose LHS/RHS there.</p>}
      {kind === 'companies' && <label>Ownership<select value={type} onChange={e => setType(e.target.value)}><option value="OWN">Our own company</option><option value="EXTERNAL">Other company</option></select></label>}
      {kind === 'persons' && <label>Role<select value={type} onChange={e => setType(e.target.value)}><option value="ENGINEER">Engineer</option><option value="SUPERVISOR">Supervisor</option><option value="OPERATOR">Operator</option><option value="OTHER">Other staff</option></select></label>}
      {kind === 'machines' && <><label>Owning company<select required value={companyId || ''} onChange={e => setCompanyId(Number(e.target.value))}><Options items={m.companies} /></select></label><label>Measurement<select value={type} onChange={e => setType(e.target.value)}><option value="HOURS">Hours</option><option value="KM">Kilometres</option></select></label></>}
      {kind === 'locations' && <label>Project<select required value={projectId || ''} onChange={e => setProjectId(Number(e.target.value))}><Options items={m.projects} /></select></label>}</div><button className="primary">Save record</button></fieldset></form></section>
    <section className="panel"><h2>Vehicle register</h2><div className="table-scroll"><table><thead><tr><th>Vehicle</th><th>Company name</th><th>Ownership</th><th>Measurement</th></tr></thead><tbody>{m.machines.map(v => { const c = m.companies.find(c => c.id === v.companyId); return <tr key={v.id}><td>{v.name}</td><td>{c?.name}</td><td>{c?.type === 'OWN' ? 'Own' : 'External'}</td><td>{v.type}</td></tr>; })}</tbody></table></div>{!m.machines.length && <p className="empty">No vehicles registered yet.</p>}</section></>;
}

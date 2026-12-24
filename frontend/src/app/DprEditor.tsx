import { useEffect, useState } from 'react';
import type { FormEvent } from 'react';
import { api, ApiError, today, litres } from './operationsApi';
import type { Masters, Row, Report, Lookup, DieselDay, DprImage } from './operationsApi';

function Options({ items, blank = 'Select...' }: { items: Lookup[]; blank?: string }) {
  return <><option value="">{blank}</option>{items.map(i => <option key={i.id} value={i.id}>{i.name}</option>)}</>;
}
function Shifts() { return <><option value="MORNING">Morning</option><option value="NIGHT">Evening / Night</option></>; }
const numberOrNull = (value: string) => value === '' ? null : Number(value);

export function Dpr({ m, onMastersChanged, target, readOnly = false }: { m: Masters; onMastersChanged?: () => Promise<void>; target?: { projectId: number; date: string } | null; readOnly?: boolean }) {
  const [date, setDate] = useState(today), [project, setProject] = useState(m.projects[0]?.id || 0), [recorder, setRecorder] = useState(m.users[0]?.id || 0);
  const [remarks, setRemarks] = useState(''), [rows, setRows] = useState<Row[]>([]), [status, setStatus] = useState('DRAFT');
  const [busy, setBusy] = useState(false), [loaded, setLoaded] = useState(false), [dirty, setDirty] = useState(false);
  const [message, setMessage] = useState(''), [error, setError] = useState(''), [retry, setRetry] = useState(0);
  const [diesel, setDiesel] = useState<DieselDay | null>(null), [dieselError, setDieselError] = useState('');
  const [selectedImages, setSelectedImages] = useState<File[]>([]), [attachedImages, setAttachedImages] = useState<DprImage[]>([]);
  const [expandedLocations, setExpandedLocations] = useState<Record<number, number>>({});
  const [expandedAllocations, setExpandedAllocations] = useState<Record<number, number>>({});
  const [companyForm, setCompanyForm] = useState<{ row: number; allocation: number } | null>(null);
  const [newCompanyName, setNewCompanyName] = useState('');
  const [newCompanyType, setNewCompanyType] = useState('EXTERNAL');
  const [companyBusy, setCompanyBusy] = useState(false);
  const [companyError, setCompanyError] = useState('');
  const company = (id: number) => m.companies.find(c => c.id === m.machines.find(v => v.id === id)?.companyId);
  const locations = m.locations.filter(l => l.projectId === project);
  const resolveLocationId = (value: string) => locations.find(l => l.name.trim().toLowerCase() === value.trim().toLowerCase())?.id ?? null;
  const locationLabel = (location: { locationId: number | null; locationText: string | null }) => location.locationText || locations.find(l => l.id === location.locationId)?.name || 'Not recorded';
  useEffect(() => { if (target) { setProject(target.projectId); setDate(target.date); } }, [target]);
  useEffect(() => {
    const abort = new AbortController();
    setRows([]); setRemarks(''); setStatus('DRAFT'); setLoaded(false); setDirty(false); setError(''); setMessage(''); setBusy(false); setExpandedLocations({}); setExpandedAllocations({}); setSelectedImages([]); setAttachedImages([]);
    if (!project) return () => abort.abort();
    setBusy(true);
    api<Report>(`dpr?projectId=${project}&date=${date}`, 'GET', undefined, abort.signal).then(r => {
      setRows(r.rows.map(row => ({ ...row, shift: row.shift === 'NIGHT' ? 'NIGHT' : 'MORNING' }))); setRemarks(r.remarks || ''); setRecorder(r.preparedBy); setStatus(r.status); setAttachedImages(r.images || []); setLoaded(true); setMessage('Saved DPR loaded.');
    }).catch(e => {
      if (abort.signal.aborted) return;
      if (e instanceof ApiError && e.status === 404) { setLoaded(true); setMessage('New DPR - add vehicles below.'); } else setError(e.message);
    }).finally(() => { if (!abort.signal.aborted) setBusy(false); });
    return () => abort.abort();
  }, [project, date, retry]);
  useEffect(() => {
    const abort = new AbortController(); setDiesel(null); setDieselError('');
    api<DieselDay>(`diesel?date=${date}`, 'GET', undefined, abort.signal).then(setDiesel).catch(e => { if (!abort.signal.aborted) setDieselError(e.message); });
    return () => abort.abort();
  }, [date, retry]);
  useEffect(() => {
    const warn = (event: BeforeUnloadEvent) => { if (dirty) event.preventDefault(); };
    window.addEventListener('beforeunload', warn); return () => window.removeEventListener('beforeunload', warn);
  }, [dirty]);
  const canChange = () => !dirty || window.confirm('Discard unsaved DPR changes?');
  const update = (index: number, change: Partial<Row>) => { setRows(previous => previous.map((r, i) => i === index ? { ...r, ...change } : r)); setDirty(true); setMessage(''); };
  const updateWorkStatus = (index: number, workStatus: string) => update(index, workStatus === 'BREAKDOWN'
    ? { workStatus, locations: [], workDescription: null, startingReading: null, closingReading: null, totalTrips: null, companyId: null, allocations: [], personId: null, engineerId: null, supervisorId: null, issue: false, issueDescription: null, dieselMorningLitres: null, dieselNightLitres: null }
    : { workStatus });
  const addLocation = (index: number) => {
    const current = rows[index]?.locations ?? [];
    update(index, { locations: [...current, { locationId: null, endLocationId: null, locationText: '', endLocationText: null, side: null, shift: null }] });
    setExpandedLocations(previous => ({ ...previous, [index]: current.length }));
  };
  const removeLocation = (index: number, locationIndex: number) => {
    const current = rows[index]?.locations ?? [];
    const next = current.filter((_, position) => position !== locationIndex);
    update(index, { locations: next });
    setExpandedLocations(previous => ({ ...previous, [index]: next.length ? Math.min(previous[index] ?? 0, next.length - 1) : -1 }));
  };
  const addAllocation = (index: number) => {
    const current = rows[index]?.allocations ?? [];
    update(index, { allocations: [...current, { companyId: m.companies[0]?.id || 0, quantity: 0, trips: null, shift: null, remarks: null }] });
    setExpandedAllocations(previous => ({ ...previous, [index]: current.length }));
  };
  const removeAllocation = (index: number, allocationIndex: number) => {
    const current = rows[index]?.allocations ?? [];
    const next = current.filter((_, position) => position !== allocationIndex);
    update(index, { allocations: next });
    setExpandedAllocations(previous => ({ ...previous, [index]: next.length ? Math.min(previous[index] ?? 0, next.length - 1) : -1 }));
    if (companyForm?.row === index && companyForm.allocation === allocationIndex) setCompanyForm(null);
  };
  async function createCompany(rowIndex: number, allocationIndex: number) {
    if (!newCompanyName.trim()) { setCompanyError('Enter a company name.'); return; }
    setCompanyBusy(true); setCompanyError('');
    try {
      const companyRecord = await api<Lookup>('masters/companies', 'POST', { name: newCompanyName.trim(), type: newCompanyType });
      update(rowIndex, { allocations: rows[rowIndex].allocations.map((allocation, index) => index === allocationIndex ? { ...allocation, companyId: companyRecord.id } : allocation) });
      setCompanyForm(null); setNewCompanyName('');
      await onMastersChanged?.();
    } catch (e) { setCompanyError((e as Error).message); } finally { setCompanyBusy(false); }
  }
  function add(type: string) {
    const v = m.machines.find(v => company(v.id)?.type === type); if (!v) return;
    setRows([...rows, { machineId: v.id, shift: 'MORNING', workingDay: null, totalTrips: null, issue: false, issueDescription: null, otherRemarks: null, engineerId: null, supervisorId: null, personId: null, companyId: null, locationId: null, endLocationId: null, workDescription: '', startingReading: null, closingReading: null, workStatus: 'WORKING', locations: [], allocations: [], dieselMorningLitres: null, dieselNightLitres: null, dieselTotalLitres: null }]);
    setDirty(true); setMessage('');
  }
  async function save(e: FormEvent) {
    e.preventDefault(); setBusy(true); setError(''); setMessage('');
    try {
      const r = await api<Report>('dpr', 'PUT', { reportDate: date, projectId: project, preparedBy: recorder, remarks, rows: rows.map(row => ({ ...row, locationId: null, endLocationId: null })) });
      const uploaded: DprImage[] = [];
      for (const file of selectedImages) { const form = new FormData(); form.append('image', file); uploaded.push(await api<DprImage>(`dpr/${r.id}/images`, 'POST', form)); }
      setRows(r.rows); setStatus(r.status); setAttachedImages([...(r.images || []), ...uploaded]); setSelectedImages([]); setDirty(false); setMessage('DPR saved successfully.');
    } catch (e) { setError((e as Error).message); } finally { setBusy(false); }
  }
  return <form onSubmit={save} data-dirty={dirty}>
    <section className="panel"><div className="section-heading"><div><h2>Daily progress report</h2><p>Record readings once. Add all worked locations and company allocations to the same entry.</p></div><span className="badge">{status}</span></div>
      <div className="form-grid"><label>Report date<input type="date" required value={date} disabled={busy || readOnly} onChange={e => { if (e.target.value && canChange()) setDate(e.target.value); }} /></label>
        <label>Project<select required value={project || ''} disabled={busy || readOnly} onChange={e => { if (canChange()) setProject(Number(e.target.value)); }}><Options items={m.projects} /></select></label>
        <label>Prepared by<select required value={recorder || ''} disabled={busy || readOnly || status !== 'DRAFT'} onChange={e => { setRecorder(Number(e.target.value)); setDirty(true); }}><Options items={m.users} /></select></label></div>
      <p>Enter each vehicle under the Morning or Evening/Night shift. Blank days/trips mean not recorded.</p>
      <p>Locations are dynamic: type the current chainage or place directly. Setup locations are only suggestions; they are not required.</p>
    </section>
    {error && <p className="notice error" role="alert">{error} {!loaded && <button type="button" onClick={() => setRetry(r => r + 1)}>Retry</button>}</p>}
    {message && <p className="notice" role="status">{message}</p>}{busy && <p role="status">Loading or saving DPR...</p>}
    {dieselError && <p className="notice error" role="alert">Diesel totals unavailable: {dieselError}</p>}
    {!project && <p className="notice">Create a project in Setup to begin.</p>}
    <fieldset disabled={busy || readOnly || !loaded || status !== 'DRAFT'}>
      {['OWN', 'EXTERNAL'].map(type => <section className="panel" key={type}>
        <div className="section-heading"><h2>{type === 'OWN' ? 'Our own vehicles' : 'Other companies’ vehicles / vendors'}</h2><button type="button" onClick={() => add(type)} disabled={readOnly || !m.machines.some(v => type === 'OWN' ? company(v.id)?.type === 'OWN' : company(v.id)?.type !== 'OWN')}>+ Add vehicle entry</button></div>
        <datalist id={`dpr-locations-${project}`}>{locations.map(location => <option key={location.id} value={location.name} />)}</datalist>
        <div className="table-scroll"><table className="dpr-table"><thead><tr>{['Vehicle / Owner', 'Status', 'Period', 'Locations / Sections', 'Work description', 'S.R / C.R / Total', 'Days / Trips', 'Company allocations', 'Diesel (L) / Total', 'People', 'Remarks', ''].map((h, i) => <th key={i}>{h}</th>)}</tr></thead><tbody>
          {rows.map((r, i) => {
            if (type === 'OWN' ? company(r.machineId)?.type !== 'OWN' : company(r.machineId)?.type === 'OWN') return null;
            const fullBreakdown = r.workStatus === 'BREAKDOWN';
            if (fullBreakdown) return <tr key={i} className="breakdown-row"><td colSpan={12}><div className="breakdown-editor">
              <div><strong>{m.machines.find(v => v.id === r.machineId)?.name || 'Vehicle'}</strong><small className="block">{company(r.machineId)?.name}</small></div>
              <label>Status<select aria-label={`Work status ${i + 1}`} value={r.workStatus} onChange={e => updateWorkStatus(i, e.target.value)}><option value="WORKING">Working</option><option value="BREAKDOWN">Full breakdown</option><option value="NO_WORK">No work</option></select></label>
              <label>Period<select aria-label={`Shift ${i + 1}`} value={r.shift} onChange={e => update(i, { shift: e.target.value })}><Shifts /></select></label>
              <label>Working day<select aria-label={`Working day ${i + 1}`} value={r.workingDay ?? ''} onChange={e => update(i, { workingDay: numberOrNull(e.target.value) })}><option value="">Not recorded</option>{[0, 0.5, 1].map(v => <option key={v}>{v}</option>)}</select></label>
              <label>Remarks / breakdown reason<textarea aria-label={`Remarks ${i + 1}`} required value={r.otherRemarks || ''} onChange={e => update(i, { otherRemarks: e.target.value || null })} /></label>
              <button type="button" onClick={() => { setRows(rows.filter((_, n) => n !== i)); setDirty(true); }}>Remove entry</button>
            </div></td></tr>;
            const total = r.startingReading === null || r.closingReading === null ? null : r.closingReading - r.startingReading;
            const unit = m.machines.find(v => v.id === r.machineId)?.type === 'KM' ? 'km' : 'hrs';
            const allocated = r.allocations.reduce((sum, a) => sum + a.quantity, 0);
            const periodDiesel = r.shift === 'NIGHT' ? r.dieselNightLitres : r.dieselMorningLitres;
            const expandedLocation = expandedLocations[i] ?? (r.locations.length ? r.locations.length - 1 : -1);
            const expandedAllocation = expandedAllocations[i] ?? (r.allocations.length ? r.allocations.length - 1 : -1);
            return <tr key={i}>
              <td><select aria-label={`Vehicle ${i + 1}`} required disabled={fullBreakdown} value={r.machineId} onChange={e => update(i, { machineId: Number(e.target.value) })}><Options items={m.machines.filter(v => type === 'OWN' ? company(v.id)?.type === 'OWN' : company(v.id)?.type !== 'OWN')} /></select><p>{company(r.machineId)?.name}</p></td>
              <td><label>Status<select aria-label={`Work status ${i + 1}`} value={r.workStatus} onChange={e => updateWorkStatus(i, e.target.value)}><option value="WORKING">Working</option><option value="BREAKDOWN">Full breakdown</option><option value="NO_WORK">No work</option></select></label><small>Full breakdown keeps only Period, Working day and Remarks editable.</small></td>
              <td><label>Period<select aria-label={`Shift ${i + 1}`} value={r.shift} onChange={e => update(i, { shift: e.target.value })}><Shifts /></select></label></td>
              <td className="work-details">{r.locations.map((l, j) => expandedLocation === j ? <div className="entry-detail" key={j}>
                <label>Location / From<input aria-label={`From location ${i + 1}.${j + 1}`} list={`dpr-locations-${project}`} required value={l.locationText ?? locations.find(x => x.id === l.locationId)?.name ?? ''} onChange={e => { const text = e.target.value; const id = resolveLocationId(text); update(i, { locations: r.locations.map((x, n) => n === j ? { ...x, locationId: id, locationText: text, endLocationId: x.endLocationId === id ? null : x.endLocationId } : x) }); }} /></label>
                <label>To (optional)<input aria-label={`To location ${i + 1}.${j + 1}`} list={`dpr-locations-${project}`} value={l.endLocationText ?? locations.find(x => x.id === l.endLocationId)?.name ?? ''} onChange={e => { const text = e.target.value; update(i, { locations: r.locations.map((x, n) => n === j ? { ...x, endLocationId: resolveLocationId(text), endLocationText: text || null } : x) }); }} /></label>
                <label>Road side<select aria-label={`Side ${i + 1}.${j + 1}`} value={l.side || ''} onChange={e => update(i, { locations: r.locations.map((x, n) => n === j ? { ...x, side: e.target.value || null } : x) })}><option value="">Unspecified</option><option>LHS</option><option>RHS</option><option value="BOTH">Both</option></select></label>
                <label>Location shift<select aria-label={`Location shift ${i + 1}.${j + 1}`} value={l.shift || ''} onChange={e => update(i, { locations: r.locations.map((x, n) => n === j ? { ...x, shift: e.target.value || null } : x) })}><option value="">Not specified</option><Shifts /></select></label>
                <small>{l.endLocationText || l.endLocationId ? 'Between' : 'At'} {locationLabel(l)}{l.endLocationText || l.endLocationId ? ` and ${l.endLocationText || locations.find(x => x.id === l.endLocationId)?.name || 'Not recorded'}` : ''} {l.side}</small>
                <button type="button" onClick={() => removeLocation(i, j)}>Remove location</button>
              </div> : <button type="button" className="location-collapsed" key={j} onClick={() => setExpandedLocations(previous => ({ ...previous, [i]: j }))}>{l.endLocationText || l.endLocationId ? 'Between' : 'At'} {locationLabel(l)}{l.endLocationText || l.endLocationId ? ` and ${l.endLocationText || locations.find(x => x.id === l.endLocationId)?.name || 'Not recorded'}` : ''} · {l.side || 'Side unspecified'} <span>Expand</span></button>)}<button type="button" onClick={() => addLocation(i)}>+ Add location</button></td>
              <td><textarea disabled={fullBreakdown} aria-label={`Work description ${i + 1}`} required={r.workStatus === 'WORKING'} maxLength={4000} value={r.workDescription || ''} onChange={e => update(i, { workDescription: e.target.value || null })} /></td>
              <td><label>Starting reading<input disabled={fullBreakdown} aria-label={`Starting reading ${i + 1}`} type="number" min="0" step="0.001" required={r.workStatus === 'WORKING'} value={r.startingReading ?? ''} onChange={e => update(i, { startingReading: numberOrNull(e.target.value) })} /></label>
                <label>Closing reading<input disabled={fullBreakdown} aria-label={`Closing reading ${i + 1}`} type="number" min={r.startingReading ?? 0} step="0.001" required={r.workStatus === 'WORKING'} value={r.closingReading ?? ''} onChange={e => update(i, { closingReading: numberOrNull(e.target.value) })} /></label><strong>{total === null ? 'Not recorded' : `${litres(total)} ${unit}`}</strong></td>
              <td><label>Working days<select aria-label={`Working day ${i + 1}`} value={r.workingDay ?? ''} onChange={e => update(i, { workingDay: numberOrNull(e.target.value) })}><option value="">Not recorded</option>{[0, 0.5, 1].map(v => <option key={v}>{v}</option>)}</select></label>
                <label>Total trips<input disabled={fullBreakdown} aria-label={`Trips ${i + 1}`} type="number" min="0" step="1" value={r.totalTrips ?? ''} onChange={e => update(i, { totalTrips: numberOrNull(e.target.value) })} /></label></td>
              <td className="work-details">{r.allocations.map((a, j) => expandedAllocation === j ? <div className="entry-detail" key={j}><label>Company<select disabled={fullBreakdown} aria-label={`Allocation company ${i + 1}.${j + 1}`} required value={a.companyId || ''} onChange={e => update(i, { allocations: r.allocations.map((x, n) => n === j ? { ...x, companyId: Number(e.target.value) } : x) })}><Options items={m.companies} /></select></label>
                  <button type="button" disabled={fullBreakdown} onClick={() => { setCompanyForm({ row: i, allocation: j }); setNewCompanyName(''); setCompanyError(''); }}>+ Add company</button>
                  {companyForm?.row === i && companyForm.allocation === j && <div className="inline-company-form"><label>New company name<input autoFocus maxLength={200} value={newCompanyName} onChange={e => setNewCompanyName(e.target.value)} /></label><label>Ownership<select value={newCompanyType} onChange={e => setNewCompanyType(e.target.value)}><option value="EXTERNAL">Other company</option><option value="VENDOR">Vendor</option><option value="OWN">Our own company</option></select></label><div><button type="button" className="primary" disabled={companyBusy} onClick={() => void createCompany(i, j)}>{companyBusy ? 'Saving...' : 'Save company'}</button><button type="button" disabled={companyBusy} onClick={() => setCompanyForm(null)}>Cancel</button></div>{companyError && <p className="notice error">{companyError}</p>}</div>}
                  <label>Allocated {unit}<input disabled={fullBreakdown} aria-label={`Allocation quantity ${i + 1}.${j + 1}`} type="number" min="0" step="0.001" required value={a.quantity} onChange={e => update(i, { allocations: r.allocations.map((x, n) => n === j ? { ...x, quantity: Number(e.target.value) } : x) })} /></label>
                  <label>Trips (optional)<input disabled={fullBreakdown} type="number" min="0" step="1" value={a.trips ?? ''} onChange={e => update(i, { allocations: r.allocations.map((x, n) => n === j ? { ...x, trips: numberOrNull(e.target.value) } : x) })} /></label>
                  <label>Allocation notes<input disabled={fullBreakdown} value={a.remarks || ''} onChange={e => update(i, { allocations: r.allocations.map((x, n) => n === j ? { ...x, remarks: e.target.value || null } : x) })} /></label>
                  <button type="button" disabled={fullBreakdown} onClick={() => removeAllocation(i, j)}>Remove allocation</button></div> : <button type="button" className="allocation-collapsed" key={j} onClick={() => setExpandedAllocations(previous => ({ ...previous, [i]: j }))}>{m.companies.find(companyRecord => companyRecord.id === a.companyId)?.name || 'Company not selected'} · {litres(a.quantity)} {unit}{a.trips === null ? '' : ` · ${a.trips} trips`} <span>Expand</span></button>)}
                <button type="button" disabled={fullBreakdown || r.workStatus !== 'WORKING'} onClick={() => addAllocation(i)}>+ Add allocation</button>
                {total !== null && <p>{litres(allocated)} {unit} allocated; {litres(total - allocated)} {unit} unallocated.</p>}</td>
            <td className="dpr-diesel-cell"><label>Diesel (L)<input disabled={fullBreakdown} aria-label={`Diesel ${i + 1}`} type="number" min="0" step="0.001" value={periodDiesel ?? ''} onChange={e => update(i, r.shift === 'NIGHT' ? { dieselNightLitres: numberOrNull(e.target.value) } : { dieselMorningLitres: numberOrNull(e.target.value) })} /></label>
              {r.dieselMorningLitres !== null || r.dieselNightLitres !== null ? <strong>Total: {litres((r.dieselMorningLitres ?? 0) + (r.dieselNightLitres ?? 0))} L</strong> : null}</td>
              <td><label>People<select disabled={fullBreakdown} aria-label={`People ${i + 1}`} value={r.personId || ''} onChange={e => update(i, { personId: numberOrNull(e.target.value) })}><Options items={m.persons} /></select></label></td>
              <td><label>Remarks<textarea aria-label={`Remarks ${i + 1}`} required={r.workStatus !== 'WORKING'} maxLength={4000} value={r.otherRemarks || ''} onChange={e => update(i, { otherRemarks: e.target.value || null })} /></label></td>
              <td><button type="button" onClick={() => { setRows(rows.filter((_, n) => n !== i)); setDirty(true); }}>Remove entry</button></td>
            </tr>;
          })}
        </tbody></table></div>{!rows.some(r => company(r.machineId)?.type === type) && <p className="empty">No entries. Add a vehicle above, or register one in Setup.</p>}
      </section>)}
      <section className="panel"><label>Daily DPR images<input type="file" accept="image/jpeg,image/png,image/webp,image/gif" multiple onChange={e => { setSelectedImages(Array.from(e.target.files || [])); setDirty(true); }} /></label>{selectedImages.length > 0 && <p>{selectedImages.length} image{selectedImages.length === 1 ? '' : 's'} selected for upload.</p>}{attachedImages.length > 0 && <ul className="dpr-images-list">{attachedImages.map(image => <li key={image.id}><a href={`/api/dpr/images/${image.id}`} target="_blank" rel="noreferrer">{image.fileName}</a></li>)}</ul>}<label>Report remarks<textarea value={remarks} onChange={e => { setRemarks(e.target.value); setDirty(true); }} /></label><div className="section-heading"><p>{new Set(rows.map(r => r.machineId)).size} vehicles</p><button className="primary" disabled={readOnly || !rows.length || !recorder}>Save daily DPR</button></div></section>
    </fieldset>
  </form>;
}

import { useEffect, useRef, useState } from 'react';
import { api, litres, today } from './operationsApi';
import type { Lookup, Report, DieselDay, VehicleDprHistory } from './operationsApi';
import { csvFileName, downloadCsv } from './csvExport';

type Summary = { id: number; reportDate: string; projectId: number; projectName: string; preparedByName: string; status: string; vehicleCount: number; updatedAt: string };
type ReportPage = { items: Summary[]; totalCount: number; page: number; pageSize: number; projects: Lookup[] };
type Detail = { report: Report; projectName: string; preparedByName: string; updatedAt: string; machines: Lookup[]; companies: Lookup[]; locations: Lookup[]; persons: Lookup[] };
const dateLabel = (date: string) => date.split('-').reverse().join('-');
const shiftLabel = (shift: string | null) => shift === 'DAILY' ? 'Whole day' : shift === 'MORNING' ? 'Morning' : shift === 'NIGHT' ? 'Evening / Night' : 'Not specified';
const name = (items: Lookup[], id: number | null | undefined) => id == null ? 'Not recorded' : items.find(i => i.id === id)?.name ?? `Record #${id}`;
const locationName = (items: Lookup[], id: number | null | undefined, text: string | null | undefined) => text || name(items, id);
const reading = (value: number | null) => value === null ? 'Not recorded' : litres(value);

export function StoredDprs({ onEditReport, machines, readOnly = false }: { onEditReport?: (projectId: number, date: string) => void; machines: Lookup[]; readOnly?: boolean }) {
  const [date, setDate] = useState(''), [project, setProject] = useState(''), [page, setPage] = useState(1);
  const [projects, setProjects] = useState<Lookup[]>([]), [result, setResult] = useState<ReportPage | null>(null);
  const [loading, setLoading] = useState(true), [exporting, setExporting] = useState(false), [error, setError] = useState(''), [exportMessage, setExportMessage] = useState(''), [refresh, setRefresh] = useState(0);
  const [selected, setSelected] = useState<number | null>(null);
  const [deletingId, setDeletingId] = useState<number | null>(null);
  useEffect(() => {
    const abort = new AbortController(); setLoading(true); setError(''); setResult(null);
    const query = new URLSearchParams({ page: String(page), pageSize: '25' });
    if (date) query.set('date', date);
    if (project) query.set('projectId', project);
    api<ReportPage>(`dpr/records?${query}`, 'GET', undefined, abort.signal).then(data => { setResult(data); setProjects(data.projects); }).catch(e => { if (!abort.signal.aborted) setError(e.message); }).finally(() => { if (!abort.signal.aborted) setLoading(false); });
    return () => abort.abort();
  }, [date, project, page, refresh]);
  const resetSelection = () => { setSelected(null); setPage(1); };
  async function deleteDpr(id: number, dateLabelText: string) {
    if (!window.confirm(`Delete draft DPR for ${dateLabelText}? Its saved work and DPR-linked fuel will be removed.`)) return;
    setDeletingId(id); setError('');
    try { await api(`dpr/records/${id}`, 'DELETE'); setSelected(current => current === id ? null : current); setResult(current => current ? { ...current, items: current.items.filter(item => item.id !== id), totalCount: Math.max(0, current.totalCount - 1) } : current); }
    catch (e) { setError((e as Error).message); } finally { setDeletingId(null); }
  }
  async function exportDprs() {
    setExporting(true); setError(''); setExportMessage('');
    try {
      const query = new URLSearchParams({ page: '1', pageSize: '100' });
      if (date) query.set('date', date);
      if (project) query.set('projectId', project);
      const first = await api<ReportPage>(`dpr/records?${query}`);
      const pageCount = Math.ceil(first.totalCount / first.pageSize);
      const pages = await Promise.all(Array.from({ length: Math.max(0, pageCount - 1) }, (_, index) => api<ReportPage>(`dpr/records?${new URLSearchParams({ page: String(index + 2), pageSize: '100', ...(date ? { date } : {}), ...(project ? { projectId: project } : {}) })}`)));
      const summaries = [first, ...pages].flatMap(pageResult => pageResult.items);
      if (!summaries.length) { setExportMessage('There are no Daily DPR records matching the current filters to export.'); return; }
      const details = await Promise.all(summaries.map(summary => api<Detail>(`dpr/records/${summary.id}`)));
      const rows = details.flatMap(detail => detail.report.rows.map(row => {
        const machine = detail.machines.find(item => item.id === row.machineId);
        const owner = detail.companies.find(item => item.id === machine?.companyId);
        const locations = (row.locations || []).map(location => location.endLocationId || location.endLocationText
          ? `Between ${locationName(detail.locations, location.locationId, location.locationText)} and ${locationName(detail.locations, location.endLocationId, location.endLocationText)}`
          : `At ${locationName(detail.locations, location.locationId, location.locationText)}`);
        const sides = (row.locations || []).map(location => location.side || 'Not specified');
        const status = row.workStatus === 'BREAKDOWN' ? 'Breakdown (BD)' : row.workStatus === 'NO_WORK' ? 'No work' : 'Working';
        return [detail.report.reportDate, detail.projectName, machine?.name || `Record #${row.machineId}`, owner?.name || 'Not recorded', status, shiftLabel(row.shift), locations.join(' | ') || 'Not recorded', sides.join(' | ') || 'Not specified', row.workDescription || 'Not recorded', reading(row.startingReading), reading(row.closingReading), row.workingDay ?? 'Not recorded', row.totalTrips ?? 'Not recorded', name(detail.persons, row.personId ?? row.engineerId ?? row.supervisorId), row.otherRemarks || 'No remarks'];
      }));
      const headers = ['Report date', 'Project', 'Vehicle', 'Company', 'Status', 'Period', 'Location', 'Road side', 'Work description', 'Starting reading', 'Closing reading', 'Working days', 'Trips', 'People', 'Remarks'];
      const fileName = date ? csvFileName('daily-dpr', date, date) : 'daily-dpr-all-dates.csv';
      downloadCsv(fileName, [headers, ...rows]);
      setExportMessage(`Daily DPR CSV exported as ${fileName}.`);
    } catch (e) { setError((e as Error).message); }
    finally { setExporting(false); }
  }
  return <>
    <section className="panel"><div className="section-heading"><div><h2>Stored DPRs</h2><p>Review records retrieved from the database. This screen is read-only.</p></div><div className="smart-report-actions"><button type="button" onClick={() => { setSelected(null); setRefresh(r => r + 1); }}>Refresh saved records</button><button type="button" disabled={exporting} onClick={() => void exportDprs()}>{exporting ? 'Preparing...' : 'Export CSV'}</button></div></div>
      <div className="form-grid"><label>DPR date (optional)<input type="date" value={date} onChange={e => { setDate(e.target.value); resetSelection(); }} /></label>
        <label>Project filter<select value={project} onChange={e => { setProject(e.target.value); resetSelection(); }}><option value="">All projects</option>{projects.map(p => <option value={p.id} key={p.id}>{p.name}</option>)}</select></label>
        <div className="filter-action"><button type="button" onClick={() => { setDate(''); setProject(''); resetSelection(); }}>Show all dates and projects</button></div></div>
      {loading && <p role="status">Loading saved DPRs...</p>}
      {error && <p role="alert" className="notice error">{error}</p>}
      {exportMessage && <p className="notice success" role="status">{exportMessage}</p>}
      {result && <><p>{result.totalCount} saved report{result.totalCount === 1 ? '' : 's'}{date ? ` on ${dateLabel(date)}` : ''}.</p>
        {result.items.length ? <div className="table-scroll"><table><caption className="sr-only">Saved daily progress reports</caption><thead><tr><th>Date</th><th>Project</th><th>Status</th><th>Vehicles</th><th>Prepared by</th><th>Last saved</th><th>View</th></tr></thead><tbody>
          {result.items.map(r => <tr key={r.id} className={selected === r.id ? 'selected-record' : ''}><td>{dateLabel(r.reportDate)}</td><td>{r.projectName}</td><td>{r.status}</td><td>{r.vehicleCount}</td><td>{r.preparedByName}</td><td>{new Date(r.updatedAt).toLocaleString()}</td><td><button type="button" aria-label={`View DPR ${r.id} for ${r.projectName} on ${r.reportDate}`} onClick={() => setSelected(r.id)}>View DPR</button>{!readOnly && r.status === 'DRAFT' && onEditReport && <button type="button" className="primary" aria-label={`Edit DPR ${r.id} for ${r.projectName} on ${r.reportDate}`} onClick={() => onEditReport(r.projectId, r.reportDate)}>Edit DPR</button>}{!readOnly && r.status === 'DRAFT' && <button type="button" disabled={deletingId === r.id} onClick={() => void deleteDpr(r.id, dateLabel(r.reportDate))}>{deletingId === r.id ? 'Deleting...' : 'Delete'}</button>}</td></tr>)}
        </tbody></table></div> : <p className="empty">No saved DPRs found{date || project ? ' for these filters. Clear the filters to see other reports.' : '. Save a report in Daily DPR, then return here to review it.'}</p>}
        <div className="section-heading pagination"><button type="button" disabled={page === 1} onClick={() => { setSelected(null); setPage(p => p - 1); }}>Previous page</button><span>Page {page} of {Math.max(1, Math.ceil(result.totalCount / result.pageSize))}</span><button type="button" disabled={page * result.pageSize >= result.totalCount} onClick={() => { setSelected(null); setPage(p => p + 1); }}>Next page</button></div>
      </>}
    </section>
    {selected !== null && <SavedReport key={`${selected}:${refresh}`} id={selected} onClose={() => setSelected(null)} onEditReport={onEditReport} />}
    <VehicleDprHistoryPanel machines={machines} />
  </>;
}

function VehicleDprHistoryPanel({ machines }: { machines: Lookup[] }) {
  const [machineId, setMachineId] = useState(machines[0]?.id || 0);
  const [fromDate, setFromDate] = useState(today), [toDate, setToDate] = useState(today), [shift, setShift] = useState('');
  const [history, setHistory] = useState<VehicleDprHistory | null>(null), [expanded, setExpanded] = useState(true);
  const [loading, setLoading] = useState(false), [error, setError] = useState('');
  useEffect(() => { if (!machines.some(machine => machine.id === machineId)) setMachineId(machines[0]?.id || 0); }, [machines, machineId]);
  async function load() {
    if (!machineId) { setError('Register a vehicle before searching its DPR history.'); return; }
    setLoading(true); setError('');
    try {
      const query = new URLSearchParams({ machineId: String(machineId), fromDate, toDate });
      if (shift) query.set('shift', shift);
      setHistory(await api<VehicleDprHistory>(`dpr/vehicle-history?${query}`)); setExpanded(true);
    } catch (e) { setError((e as Error).message); setHistory(null); } finally { setLoading(false); }
  }
  const clearHistory = () => setHistory(null);
  return <section className="panel vehicle-dpr-history"><div className="section-heading"><div><h2>Vehicle DPR details</h2><p>Choose a vehicle, date range and optional shift to review its saved DPR entries. This view is read-only.</p></div></div>
    <div className="form-grid"><label>Vehicle<select required value={machineId || ''} onChange={e => { setMachineId(Number(e.target.value)); clearHistory(); }}><option value="">Select vehicle</option>{machines.map(machine => <option key={machine.id} value={machine.id}>{machine.name}</option>)}</select></label>
      <label>From date<input type="date" required value={fromDate} onChange={e => { setFromDate(e.target.value); clearHistory(); }} /></label>
      <label>To date<input type="date" required value={toDate} onChange={e => { setToDate(e.target.value); clearHistory(); }} /></label>
      <label>Shift (optional)<select value={shift} onChange={e => { setShift(e.target.value); clearHistory(); }}><option value="">Both shifts</option><option value="MORNING">Morning</option><option value="NIGHT">Evening / Night</option></select></label>
      <div className="filter-action"><button type="button" className="primary" disabled={loading || !machineId} onClick={() => void load()}>{loading ? 'Loading...' : 'Get vehicle DPR'}</button></div></div>
    {error && <p role="alert" className="notice error">{error}</p>}
    <div className="registered-companies-actions"><button type="button" className="registered-companies-button" disabled={!history} onClick={() => setExpanded(value => !value)}>Vehicle DPR details</button>{history && <button type="button" onClick={() => setExpanded(value => !value)}>{expanded ? 'Collapse' : 'Expand'}</button>}</div>
    {history && expanded ? history.items.length ? <VehicleDprHistoryTable history={history} /> : <p className="empty">No DPR entries found for this vehicle and date range.</p> : !history ? <p className="empty">Select the filters and click Get vehicle DPR to load saved entries.</p> : null}
  </section>;
}

function VehicleDprHistoryTable({ history }: { history: VehicleDprHistory }) {
  return <div className="table-scroll"><table className="saved-work-table"><caption className="sr-only">Vehicle DPR history</caption><thead><tr><th>Date</th><th>Vehicle / Owner</th><th>Status</th><th>Period</th><th>Locations / Sections</th><th>Work description</th><th>S.R / C.R / Total</th><th>Days / Trips</th><th>Company allocations</th><th>Diesel (L) / Total</th><th>People</th><th>Remarks</th></tr></thead><tbody>{history.items.map((item, index) => {
    const row = item.row;
    const unit = history.measurementType === 'KM' ? 'km' : 'hrs';
    const total = row.startingReading === null || row.closingReading === null ? null : row.closingReading - row.startingReading;
    const locations = row.locations || [];
    const allocations = row.allocations || [];
    return <tr key={`${item.reportDate}-${row.shift}-${index}`}><td>{dateLabel(item.reportDate)}</td><td><strong>{history.machineName}</strong><p>{history.companyName}</p></td><td>{row.workStatus === 'BREAKDOWN' ? 'Breakdown (BD)' : row.workStatus === 'NO_WORK' ? 'No work' : 'Working'}</td><td>{shiftLabel(row.shift)}</td>
      <td>{locations.length ? <ul className="stored-details-list">{locations.map((location, locationIndex) => <li key={locationIndex}>{location.endLocationId || location.endLocationText ? `Between ${locationName(history.locations, location.locationId, location.locationText)} and ${locationName(history.locations, location.endLocationId, location.endLocationText)}` : `At ${locationName(history.locations, location.locationId, location.locationText)}`}<small className="block">Side: {location.side || 'Not specified'} · Shift: {shiftLabel(location.shift)}</small></li>)}</ul> : 'Not recorded'}</td>
      <td className="preserve-text">{row.workDescription || 'Not recorded'}</td><td className="numeric">{reading(row.startingReading)}<br />{reading(row.closingReading)}<br /><strong>{total === null ? 'Not recorded' : `${litres(total)} ${unit}`}</strong></td><td>Days: {row.workingDay ?? 'Not recorded'}<p>Trips: {row.totalTrips ?? 'Not recorded'}</p></td>
      <td>{allocations.length ? <ul className="stored-details-list">{allocations.map((allocation, allocationIndex) => <li key={allocationIndex}><strong>{name(history.companies, allocation.companyId)}</strong>: {litres(allocation.quantity)} {unit}{allocation.trips === null ? '' : ` · ${allocation.trips} trips`}{allocation.remarks && <p className="preserve-text">{allocation.remarks}</p>}</li>)}</ul> : 'No allocations recorded'}</td>
      <td className="numeric">Morning: {row.dieselMorningLitres === null ? 'Not recorded' : `${litres(row.dieselMorningLitres)} L`}<br />Evening: {row.dieselNightLitres === null ? 'Not recorded' : `${litres(row.dieselNightLitres)} L`}<br /><strong>Total: {row.dieselTotalLitres === null ? 'Not recorded' : `${litres(row.dieselTotalLitres)} L`}</strong></td><td>{name(history.persons, row.personId ?? row.engineerId ?? row.supervisorId)}</td><td className="preserve-text">{row.otherRemarks || 'No remarks'}</td></tr>;
  })}</tbody></table></div>;
}

function SavedReport({ id, onClose, onEditReport }: { id: number; onClose: () => void; onEditReport?: (projectId: number, date: string) => void }) {
  const reportElement = useRef<HTMLElement>(null);
  const [detail, setDetail] = useState<Detail | null>(null), [error, setError] = useState(''), [retry, setRetry] = useState(0);
  const [fuel, setFuel] = useState<DieselDay | null>(null), [fuelError, setFuelError] = useState('');
  useEffect(() => {
    if (detail) { reportElement.current?.focus({ preventScroll: true }); reportElement.current?.scrollIntoView({ behavior: 'smooth', block: 'start' }); }
  }, [detail]);
  useEffect(() => {
    const abort = new AbortController(); setDetail(null); setError(''); setFuel(null); setFuelError('');
    api<Detail>(`dpr/records/${id}`, 'GET', undefined, abort.signal).then(data => {
      setDetail(data);
      void api<DieselDay>(`diesel?date=${data.report.reportDate}`, 'GET', undefined, abort.signal).then(setFuel).catch(e => { if (!abort.signal.aborted) setFuelError(e.message); });
    }).catch(e => { if (!abort.signal.aborted) setError(e.message); });
    return () => abort.abort();
  }, [id, retry]);
  if (error) return <section className="panel"><p role="alert" className="notice error">Could not load this saved DPR: {error}</p><button onClick={() => setRetry(r => r + 1)}>Retry report</button><button onClick={onClose}>Close report</button></section>;
  if (!detail) return <section className="panel"><p role="status">Retrieving saved report details...</p></section>;
  const { report, machines, companies, locations, persons } = detail;
  const owner = (machineId: number) => companies.find(c => c.id === machines.find(m => m.id === machineId)?.companyId);
  const reportVehicles = new Set(report.rows.map(r => r.machineId));
  const vehicleFuel = fuel?.issues.filter(i => reportVehicles.has(i.machineId));
  return <section ref={reportElement} tabIndex={-1} className="panel saved-report" aria-label="Saved DPR details">
    <div className="section-heading"><div><p className="eyebrow">Saved report #{report.id} · {report.status === 'DRAFT' ? 'Draft' : 'Read only'}</p><h2>{detail.projectName} · {dateLabel(report.reportDate)}</h2></div><div><button type="button" onClick={onClose}>Close report</button>{report.status === 'DRAFT' && onEditReport && <button type="button" className="primary" onClick={() => onEditReport(report.projectId, report.reportDate)}>Edit draft in Daily DPR</button>}</div></div>
    <dl className="report-metadata"><div><dt>Status</dt><dd>{report.status}</dd></div><div><dt>Prepared by</dt><dd>{detail.preparedByName}</dd></div><div><dt>Last saved</dt><dd>{new Date(detail.updatedAt).toLocaleString()}</dd></div><div><dt>Vehicles</dt><dd>{reportVehicles.size}</dd></div></dl>
    {report.images?.length ? <div><strong>Daily DPR images:</strong><ul className="stored-details-list dpr-images-list">{report.images.map(image => <li key={image.id}><a href={`/api/dpr/images/${image.id}`} target="_blank" rel="noreferrer">{image.fileName}</a> ({Math.max(1, Math.round(image.fileSize / 1024))} KB)</li>)}</ul></div> : null}
    <p><strong>Report remarks:</strong> {report.remarks || 'Not recorded'}</p>
    {['OWN', 'EXTERNAL'].map(type => {
      const rows = report.rows.filter(r => type === 'OWN' ? owner(r.machineId)?.type === 'OWN' : owner(r.machineId)?.type !== 'OWN');
      return <section key={type} className="stored-fleet"><h3>{type === 'OWN' ? 'Our own vehicles' : 'Other companies’ vehicles / vendors'}</h3>
        {!rows.length ? <p>No entries in this group.</p> : <div className="table-scroll"><table className="saved-work-table"><thead><tr>{['Vehicle / Company', 'Period / Status', 'Locations / Sections', 'Work description', 'S.R', 'C.R', 'Total', 'Working days / Trips', 'Diesel (Morning / Evening / Total)', 'Company allocations', 'People', 'Remarks'].map(h => <th key={h}>{h}</th>)}</tr></thead><tbody>{rows.map((r, i) => {
          const unit = machines.find(m => m.id === r.machineId)?.type === 'KM' ? 'km' : 'hrs';
          const total = r.startingReading === null || r.closingReading === null ? null : r.closingReading - r.startingReading;
          return <tr key={i}><td><strong>{name(machines, r.machineId)}</strong><p>{owner(r.machineId)?.name}</p></td><td>{shiftLabel(r.shift)}<p>{r.workStatus === 'BREAKDOWN' ? 'Breakdown (BD)' : r.workStatus === 'NO_WORK' ? 'No work' : 'Working'}</p></td>
            <td>{r.locations.length ? <ul className="stored-details-list">{r.locations.map((l, j) => <li key={j}>{l.endLocationId || l.endLocationText ? `Between ${locationName(locations, l.locationId, l.locationText)} and ${locationName(locations, l.endLocationId, l.endLocationText)}` : `At ${locationName(locations, l.locationId, l.locationText)}`}<small className="block">Side: {l.side || 'Not specified'} · Shift: {shiftLabel(l.shift)}</small></li>)}</ul> : 'Not recorded'}</td>
            <td className="preserve-text">{r.workDescription || 'Not recorded'}</td><td className="numeric">{reading(r.startingReading)}</td><td className="numeric">{reading(r.closingReading)}</td><td className="numeric">{total === null ? 'Not recorded' : `${litres(total)} ${unit}`}</td>
            <td>Days: {r.workingDay ?? 'Not recorded'}<p>Trips: {r.totalTrips ?? 'Not recorded'}</p></td>
            <td className="numeric">Morning: {r.dieselMorningLitres === null ? 'Not recorded' : `${litres(r.dieselMorningLitres)} L`}<br />Evening: {r.dieselNightLitres === null ? 'Not recorded' : `${litres(r.dieselNightLitres)} L`}<br /><strong>Total: {r.dieselTotalLitres === null ? 'Not recorded' : `${litres(r.dieselTotalLitres)} L`}</strong></td>
            <td>{r.allocations.length ? <ul className="stored-details-list">{r.allocations.map((a, j) => <li key={j}><strong>{name(companies, a.companyId)}</strong>: {litres(a.quantity)} {unit}<small className="block">Trips: {a.trips ?? 'Not recorded'}</small>{a.remarks && <p className="preserve-text">{a.remarks}</p>}</li>)}</ul> : 'No allocations recorded'}{total !== null && <p>Unallocated: {litres(total - r.allocations.reduce((sum, a) => sum + a.quantity, 0))} {unit}</p>}</td>
            <td>{name(persons, r.personId)}</td><td className="preserve-text">{r.otherRemarks || 'No remarks'}</td></tr>;
        })}</tbody></table></div>}
      </section>;
    })}
    <section className="stored-fleet"><h3>Diesel recorded on {dateLabel(report.reportDate)}</h3><p>Fuel is stored separately from the DPR. These issues are for this report’s vehicles across all projects on this date.</p>
      {fuelError ? <p role="alert" className="notice error">Diesel records unavailable: {fuelError}</p> : !fuel ? <p role="status">Loading saved diesel issues...</p> : <>
        <p><strong>These vehicles: {litres(vehicleFuel!.reduce((sum, i) => sum + i.quantityLitres, 0))} L</strong> · Stored daily total for all vehicles: {litres(fuel.totalLitres)} L</p>
        {vehicleFuel!.length ? <div className="table-scroll"><table><thead><tr><th>Vehicle</th><th>Company</th><th>Shift</th><th>Litres</th><th>Remarks</th></tr></thead><tbody>{vehicleFuel!.map(i => <tr key={i.id}><td>{i.machineName}</td><td>{i.companyName}</td><td>{shiftLabel(i.shift)}</td><td>{litres(i.quantityLitres)}</td><td>{i.remarks || 'Not recorded'}</td></tr>)}</tbody></table></div> : <p>No diesel issues recorded for these vehicles on this date.</p>}
      </>}
    </section>
  </section>;
}

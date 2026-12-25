import { useEffect, useRef, useState } from 'react';
import type { FormEvent } from 'react';

import { api, today, litres, uploadPersonDocument } from './operationsApi';
import type { Lookup, Masters, DieselDay, DieselRange, DieselVehicleRange, PersonDocumentType } from './operationsApi';
import { Dpr } from './DprEditor';
import { StoredDprs } from './StoredDprs';
import { MasterRegisters } from './MasterRegisters';
import { SetupV2 } from './SetupV2';
import { SmartReports } from './SmartReports';
import { Expenses } from './Expenses';
import { VehicleRecords } from './VehicleRecords';
import { LabourRecords } from './LabourRecords';
import { UserManagement } from './UserManagement';
import { DashboardSummary } from './DashboardSummary';
import { csvFileName, downloadCsv } from './csvExport';
import type { AuthUser } from './operationsApi';
const empty: Masters = { companies: [], machines: [], projects: [], locations: [], users: [], persons: [], vendors: [] };
function Options({ items }: { items: Lookup[] }) { return <><option value="">Select…</option>{items.map(i => <option key={i.id} value={i.id}>{i.name}</option>)}</>; }
function Shifts() { return <><option value="MORNING">Morning</option><option value="NIGHT">Evening / Night</option></>; }

function LegacyOperationsApp({ user, onLogout }: { user: AuthUser; onLogout: () => Promise<void> }) {
  const pages = user.role === 'ADMIN'
    ? ['Daily DPR', 'Diesel tab', 'Setup', 'Records', 'Expenses', 'Labour Records', 'Vehicle Records', 'AI Reports', 'User Management']
    : ['Daily DPR', 'Diesel tab', 'Records', 'Expenses', 'Labour Records', 'Vehicle Records', 'AI Reports'];
  const visiblePages = user.role === 'ADMIN' ? ['Daily DPR', 'Records', 'Setup', 'Expenses'] : ['Daily DPR', 'Records', 'Expenses'];
  const morePages = pages.filter(item => !visiblePages.includes(item));
  const [page, setPage] = useState(pages[0]);
  const [moreMenuOpen, setMoreMenuOpen] = useState(false);
  const moreMenuRef = useRef<HTMLDivElement>(null);
  const [masters, setMasters] = useState<Masters>(empty);
  const [dprTarget, setDprTarget] = useState<{ projectId: number; date: string } | null>(null);
  const [error, setError] = useState('');
  const [loading, setLoading] = useState(true);
  async function refresh() {
    setLoading(true); setError('');
    try { setMasters(await api<Masters>('masters')); } catch (e) { setError((e as Error).message); } finally { setLoading(false); }
  }
  const canWrite = user.role !== 'VIEWER';
  useEffect(() => { if (!pages.includes(page)) setPage(pages[0]); }, [user.role, page]);
  useEffect(() => { void refresh(); }, []);
  useEffect(() => {
    if (!moreMenuOpen) return;
    const closeOnOutsideClick = (event: MouseEvent) => { if (moreMenuRef.current && !moreMenuRef.current.contains(event.target as Node)) setMoreMenuOpen(false); };
    const closeOnEscape = (event: KeyboardEvent) => { if (event.key === 'Escape') setMoreMenuOpen(false); };
    document.addEventListener('mousedown', closeOnOutsideClick); document.addEventListener('keydown', closeOnEscape);
    return () => { document.removeEventListener('mousedown', closeOnOutsideClick); document.removeEventListener('keydown', closeOnEscape); };
  }, [moreMenuOpen]);
  const navigate = (nextPage: string) => { if (page !== nextPage) setPage(nextPage); setMoreMenuOpen(false); };
  const morePageActive = morePages.includes(page);
  return <div className="app-shell"><header className="site-header"><div className="site-brand"><div className="brand-mark">RW</div><div className="brand-copy"><strong>RoadWorks</strong><span>Fleet & DPR</span></div></div>
    <nav className="main-navigation" aria-label="Main navigation">{pages.map(item => <button key={item} title={item} className={`nav-item ${page === item ? 'active' : ''}`} onClick={() => {
      if (page === item) return;
      setPage(item);
    }}><span className="nav-dot" />{item}</button>)}</nav><span className="user-pill site-user-pill">{user.username} · {user.role}</span><button type="button" className="header-logout" onClick={() => void onLogout()}>Sign out</button></header>
    <main className="main-content">{page !== 'Diesel tab' && <header className="topbar"><div><p className="eyebrow">Construction operations</p><h1>{page}</h1><p className="signed-in-user">Signed in as <strong>{user.username}</strong> · {user.role}</p></div></header>}{page === 'Records' && <DashboardSummary />}
      {error && <div role="alert" className="notice error">{error} <button onClick={() => void refresh()}>Retry connection</button></div>}
      {loading ? <p role="status">Loading companies and vehicles…</p> : !error && <>
        {!masters.users.length && page !== 'Stored DPRs' && <div className="notice">Add a recorder in Setup before saving operational records.</div>}
        {page === 'Daily DPR' && <Dpr m={masters} onMastersChanged={refresh} target={dprTarget} readOnly={!canWrite} />}
        {page === 'Diesel tab' && <Diesel m={masters} readOnly={!canWrite} />}
        {page === 'Setup' && user.role === 'ADMIN' && <SetupV2 m={masters} refresh={refresh} />}
        {page === 'Records' && <StoredDprs machines={masters.machines} readOnly={!canWrite} onEditReport={canWrite ? (projectId, date) => { setDprTarget({ projectId, date }); setPage('Daily DPR'); } : undefined} />}
        {page === 'Expenses' && <Expenses m={masters} readOnly={!canWrite} />}
        {page === 'Labour Records' && <LabourRecords m={masters} readOnly={!canWrite} />}
        {page === 'Vehicle Records' && <VehicleRecords m={masters} readOnly={!canWrite} />}
        {page === 'AI Reports' && <SmartReports m={masters} />}
        {page === 'User Management' && user.role === 'ADMIN' && <UserManagement />}
      </>}
    </main></div>;
}

export function OperationsApp({ user, onLogout }: { user: AuthUser; onLogout: () => Promise<void> }) {
  const pages = user.role === 'ADMIN'
    ? ['Daily DPR', 'Diesel tab', 'Setup', 'Records', 'Expenses', 'Labour Records', 'Vehicle Records', 'AI Reports', 'User Management']
    : ['Daily DPR', 'Diesel tab', 'Records', 'Expenses', 'Labour Records', 'Vehicle Records', 'AI Reports'];
  const visiblePages = user.role === 'ADMIN' ? ['Daily DPR', 'Records', 'Setup', 'Expenses'] : ['Daily DPR', 'Records', 'Expenses'];
  const morePages = pages.filter(item => !visiblePages.includes(item));
  const [page, setPage] = useState(pages[0]);
  const [masters, setMasters] = useState<Masters>(empty);
  const [dprTarget, setDprTarget] = useState<{ projectId: number; date: string } | null>(null);
  const [error, setError] = useState('');
  const [loading, setLoading] = useState(true);
  const [moreMenuOpen, setMoreMenuOpen] = useState(false);
  const moreMenuRef = useRef<HTMLDivElement>(null);
  async function refresh() {
    setLoading(true); setError('');
    try { setMasters(await api<Masters>('masters')); } catch (e) { setError((e as Error).message); } finally { setLoading(false); }
  }
  const canWrite = user.role !== 'VIEWER';
  useEffect(() => { if (!pages.includes(page)) setPage(pages[0]); }, [user.role, page]);
  useEffect(() => { void refresh(); }, []);
  useEffect(() => {
    if (!moreMenuOpen) return;
    const closeOnOutsideClick = (event: MouseEvent) => { if (moreMenuRef.current && !moreMenuRef.current.contains(event.target as Node)) setMoreMenuOpen(false); };
    const closeOnEscape = (event: KeyboardEvent) => { if (event.key === 'Escape') setMoreMenuOpen(false); };
    document.addEventListener('mousedown', closeOnOutsideClick); document.addEventListener('keydown', closeOnEscape);
    return () => { document.removeEventListener('mousedown', closeOnOutsideClick); document.removeEventListener('keydown', closeOnEscape); };
  }, [moreMenuOpen]);
  const navigate = (nextPage: string) => { if (page !== nextPage) setPage(nextPage); setMoreMenuOpen(false); };
  const morePageActive = morePages.includes(page);
  return <div className="app-shell"><header className="site-header"><div className="site-brand"><div className="brand-mark">RW</div><div className="brand-copy"><strong>RoadWorks</strong><span>Fleet & DPR</span></div></div>
    <nav className="main-navigation" aria-label="Main navigation">{visiblePages.map(item => <button key={item} title={item} className={`nav-item ${page === item ? 'active' : ''}`} onClick={() => navigate(item)}><span className="nav-dot" />{item}</button>)}</nav>
    <div className="more-navigation" ref={moreMenuRef}><button type="button" className={`header-menu-button ${morePageActive ? 'has-active' : ''}`} aria-label={moreMenuOpen ? 'Close more navigation' : 'Open more navigation'} aria-expanded={moreMenuOpen} aria-controls="more-navigation-panel" aria-haspopup="menu" onClick={() => setMoreMenuOpen(value => !value)}><span className="hamburger-icon" aria-hidden="true">☰</span><span>More</span>{morePageActive && <span className="menu-active-dot" aria-label="Active page in more navigation" />}</button>{moreMenuOpen && <div id="more-navigation-panel" className="more-navigation-panel" role="menu">{morePages.map(item => <button key={item} type="button" role="menuitem" title={item} className={`nav-item menu-nav-item ${page === item ? 'active' : ''}`} onClick={() => navigate(item)}><span className="nav-dot" />{item}</button>)}</div>}</div><span className="user-pill site-user-pill">{user.username} · {user.role}</span><button type="button" className="header-logout" onClick={() => void onLogout()}>Sign out</button></header>
    <main className="main-content">{page !== 'Diesel tab' && <header className="topbar"><div><p className="eyebrow">Construction operations</p><h1>{page}</h1><p className="signed-in-user">Signed in as <strong>{user.username}</strong> · {user.role}</p></div></header>}{page === 'Records' && <DashboardSummary />}
      {error && <div role="alert" className="notice error">{error} <button onClick={() => void refresh()}>Retry connection</button></div>}
      {loading ? <p role="status">Loading companies and vehicles…</p> : !error && <>
        {!masters.users.length && page !== 'Stored DPRs' && <div className="notice">Add a recorder in Setup before saving operational records.</div>}
        {page === 'Daily DPR' && <Dpr m={masters} onMastersChanged={refresh} target={dprTarget} readOnly={!canWrite} />}
        {page === 'Diesel tab' && <Diesel m={masters} readOnly={!canWrite} />}
        {page === 'Setup' && user.role === 'ADMIN' && <SetupV2 m={masters} refresh={refresh} />}
        {page === 'Records' && <StoredDprs machines={masters.machines} readOnly={!canWrite} onEditReport={canWrite ? (projectId, date) => { setDprTarget({ projectId, date }); setPage('Daily DPR'); } : undefined} />}
        {page === 'Expenses' && <Expenses m={masters} readOnly={!canWrite} />}
        {page === 'Labour Records' && <LabourRecords m={masters} readOnly={!canWrite} />}
        {page === 'Vehicle Records' && <VehicleRecords m={masters} readOnly={!canWrite} />}
        {page === 'AI Reports' && <SmartReports m={masters} />}
        {page === 'User Management' && user.role === 'ADMIN' && <UserManagement />}
      </>}
    </main></div>;
}

function Diesel({ m, readOnly = false }: { m: Masters; readOnly?: boolean }) {
  const [date, setDate] = useState(today), [toDate, setToDate] = useState(today), [day, setDay] = useState<DieselRange | null>(null), [rangeExpanded, setRangeExpanded] = useState(true);
  const [recorder] = useState(m.users[0]?.id || 0), [delivery, setDelivery] = useState(''), [supplier, setSupplier] = useState('');
  const [busy, setBusy] = useState(false), [loading, setLoading] = useState(false), [exporting, setExporting] = useState(false), [error, setError] = useState(''), [message, setMessage] = useState('');
  const [vehicleId, setVehicleId] = useState(m.machines[0]?.id || 0), [vehicleFromDate, setVehicleFromDate] = useState(today), [vehicleToDate, setVehicleToDate] = useState(today), [vehicleRange, setVehicleRange] = useState<DieselVehicleRange | null>(null), [vehicleRangeExpanded, setVehicleRangeExpanded] = useState(true), [vehicleRangeLoading, setVehicleRangeLoading] = useState(false), [vehicleRangeError, setVehicleRangeError] = useState('');
  async function loadDiesel() {
    setLoading(true); setError('');
    try { setDay(await api<DieselRange>(`diesel/range?fromDate=${date}&toDate=${toDate}`)); setRangeExpanded(true); }
    catch (e) { setError((e as Error).message); }
    finally { setLoading(false); }
  }
  async function loadVehicleDiesel() {
    setVehicleRangeLoading(true); setVehicleRangeError('');
    try { setVehicleRange(await api<DieselVehicleRange>(`diesel/vehicle-range?machineId=${vehicleId}&fromDate=${vehicleFromDate}&toDate=${vehicleToDate}`)); setVehicleRangeExpanded(true); }
    catch (e) { setVehicleRangeError((e as Error).message); }
    finally { setVehicleRangeLoading(false); }
  }
  async function save(e: FormEvent) {
    e.preventDefault(); setBusy(true); setError(''); setMessage('');
    try {
      await api('diesel/restocks', 'POST', { transactionDate: date, quantityLitres: Number(delivery), supplier, createdBy: recorder, remarks: null }); setDelivery(''); setSupplier('');
      setMessage('Diesel delivery saved.'); await loadDiesel();
    } catch (e) { setError((e as Error).message); } finally { setBusy(false); }
  }
  async function exportDiesel() {
    if (!day) { setMessage('Load a diesel date range before exporting.'); return; }
    setExporting(true); setError(''); setMessage('');
    try {
      const days = await Promise.all(day.days.map(async item => ({ issueDate: item.issueDate, day: await api<DieselDay>(`diesel?date=${item.issueDate}`) })));
      const issues = days.flatMap(item => item.day.issues.map(issue => ({ issue, issueDate: item.issueDate })));
      if (!issues.length) { setMessage('There are no diesel records matching the current date range to export.'); return; }
      const rows = [
        ['Issue date', 'Vehicle', 'Company', 'Shift', 'Quantity in litres', 'Supplier', 'Recorder', 'Relevant notes'],
        ...issues.map(({ issue, issueDate }) => [issueDate, issue.machineName, issue.companyName, issue.shift === 'MORNING' ? 'Morning' : issue.shift === 'NIGHT' ? 'Evening / Night' : 'Not specified', litres(issue.quantityLitres), '—', m.users.find(user => user.id === issue.issuedBy)?.name || (issue.issuedBy ? `User #${issue.issuedBy}` : 'Not recorded'), issue.remarks || '—'])
      ];
      const fileName = csvFileName('diesel-records', day.fromDate, day.toDate);
      downloadCsv(fileName, rows);
      setMessage(`Diesel CSV exported as ${fileName}.`);
    } catch (e) { setError((e as Error).message); }
    finally { setExporting(false); }
  }
  return <div data-dirty={Boolean(delivery || supplier)}><section className="panel diesel-range-search"><div className="section-heading"><div><h2>Diesel details by date</h2><p>Select one date or an inclusive date range, then click Get.</p></div><button type="button" disabled={!day || exporting} onClick={() => void exportDiesel()}>{exporting ? 'Preparing...' : 'Export CSV'}</button></div><div className="form-grid">
    <label>From date<input type="date" required value={date} disabled={busy} onChange={e => { if (e.target.value) { setDate(e.target.value); setDay(null); setMessage(''); } }} /></label><label>To date<input type="date" required value={toDate} disabled={busy} onChange={e => { if (e.target.value) { setToDate(e.target.value); setDay(null); setMessage(''); } }} /></label><div className="filter-action"><button type="button" className="primary" disabled={busy || loading} onClick={() => void loadDiesel()}>{loading ? 'Loading...' : 'Get'}</button></div></div></section>
    {error && <p className="notice error" role="alert">{error} <button onClick={() => void loadDiesel()}>Reload records</button></p>}{message && <p className="notice" role="status">{message}</p>}
    <section className="panel diesel-range-results"><div className="registered-companies-actions"><button type="button" className="registered-companies-button" disabled={!day} onClick={() => setRangeExpanded(value => !value)}>Diesel details by date</button>{day && <button type="button" onClick={() => setRangeExpanded(value => !value)}>{rangeExpanded ? 'Collapse' : 'Expand'}</button>}</div>{day && rangeExpanded ? <div className="table-scroll"><table><thead><tr><th>Date</th><th>Opening stock</th><th>Morning</th><th>Evening / Night</th><th>Used diesel</th><th>Available stock</th></tr></thead><tbody>{day.days.map(item => <tr key={item.issueDate}><td>{item.issueDate}</td><td className="numeric">{litres(item.openingStockLitres)} L</td><td className="numeric">{litres(item.morningLitres)} L</td><td className="numeric">{litres(item.nightLitres)} L</td><td className="numeric">{litres(item.usedDieselLitres)} L</td><td className="numeric">{litres(item.availableStockLitres)} L</td></tr>)}</tbody><tfoot><tr><th>Range total</th><th className="numeric">{litres(day.openingStockLitres)} L</th><th className="numeric">{litres(day.morningLitres)} L</th><th className="numeric">{litres(day.nightLitres)} L</th><th className="numeric">{litres(day.usedDieselLitres)} L</th><th className="numeric">{litres(day.availableStockLitres)} L</th></tr></tfoot></table></div> : !day ? <p className="empty">Select the dates and click Get to load diesel details.</p> : null}</section>
    {!!day?.unknownLitres && <p className="notice">Shift not specified: {litres(day.unknownLitres)} L (included in daily total).</p>}
    <section className="panel diesel-vehicle-results"><div className="registered-companies-actions"><button type="button" className="registered-companies-button" disabled={!vehicleRange} onClick={() => setVehicleRangeExpanded(value => !value)}>Vehicle diesel details</button>{vehicleRange && <button type="button" onClick={() => setVehicleRangeExpanded(value => !value)}>{vehicleRangeExpanded ? 'Collapse' : 'Expand'}</button>}</div><div className="form-grid"><label>Vehicle<select value={vehicleId || ''} onChange={e => { setVehicleId(Number(e.target.value)); setVehicleRange(null); }}><Options items={m.machines.map(vehicle => ({ ...vehicle, name: `${vehicle.name} — ${m.companies.find(company => company.id === vehicle.companyId)?.name || ''}` }))} /></select></label><label>From date<input type="date" value={vehicleFromDate} onChange={e => { setVehicleFromDate(e.target.value); setVehicleRange(null); }} /></label><label>To date<input type="date" value={vehicleToDate} onChange={e => { setVehicleToDate(e.target.value); setVehicleRange(null); }} /></label><div className="filter-action"><button type="button" className="primary" disabled={vehicleRangeLoading || !vehicleId} onClick={() => void loadVehicleDiesel()}>{vehicleRangeLoading ? 'Loading...' : 'Get vehicle diesel'}</button></div></div>{vehicleRangeError && <p role="alert" className="notice error">{vehicleRangeError}</p>}{vehicleRange && vehicleRangeExpanded && <div className="table-scroll"><table><thead><tr><th>Date</th><th>Morning</th><th>Evening / Night</th><th>Total</th></tr></thead><tbody>{vehicleRange.days.map(item => <tr key={item.issueDate}><td>{item.issueDate}</td><td className="numeric">{litres(item.morningLitres)} L</td><td className="numeric">{litres(item.nightLitres)} L</td><td className="numeric">{litres(item.totalLitres)} L</td></tr>)}</tbody><tfoot><tr><th>Range total</th><th className="numeric">{litres(vehicleRange.morningLitres)} L</th><th className="numeric">{litres(vehicleRange.nightLitres)} L</th><th className="numeric">{litres(vehicleRange.totalLitres)} L</th></tr></tfoot></table></div>}</section>
    {!readOnly && <section className="panel"><h2>Record a diesel delivery</h2><form onSubmit={e => void save(e)}><fieldset disabled={busy || loading}><div className="form-grid"><label>Quantity (litres)<input type="number" min="0.001" step="0.001" required value={delivery} onChange={e => setDelivery(e.target.value)} /></label><label>Supplier<input maxLength={200} value={supplier} onChange={e => setSupplier(e.target.value)} /></label></div><p>Delivery date: {date}</p><button disabled={!recorder} className="primary">Save delivery</button></fieldset></form></section>}</div>;
}

function Setup({ m, refresh }: { m: Masters; refresh: () => Promise<void> }) {
  const [kind, setKind] = useState('companies'), [name, setName] = useState(''), [type, setType] = useState('OWN'), [startDate, setStartDate] = useState('');
  const [companyId, setCompanyId] = useState(m.companies[0]?.id || 0), [projectId, setProjectId] = useState(m.projects[0]?.id || 0), [monthlyRental, setMonthlyRental] = useState('');
  const [aadhaarNumber, setAadhaarNumber] = useState(''), [aadhaarImage, setAadhaarImage] = useState<File | null>(null);
  const [bankAccountNumber, setBankAccountNumber] = useState(''), [bankIfscCode, setBankIfscCode] = useState(''), [bankImage, setBankImage] = useState<File | null>(null);
  const [panCardNumber, setPanCardNumber] = useState(''), [panCardImage, setPanCardImage] = useState<File | null>(null);
  const [busy, setBusy] = useState(false), [error, setError] = useState('');
  const [editCompanyId, setEditCompanyId] = useState<number | null>(null), [editCompanyName, setEditCompanyName] = useState(''), [editCompanyType, setEditCompanyType] = useState('OWN'), [editCompanyDate, setEditCompanyDate] = useState(''), [editBusy, setEditBusy] = useState(false), [editError, setEditError] = useState('');
  const [deleteCompanyId, setDeleteCompanyId] = useState<number | null>(null);
  const [registeredCompanies, setRegisteredCompanies] = useState<Lookup[]>([]), [companiesLoaded, setCompaniesLoaded] = useState(false), [companiesExpanded, setCompaniesExpanded] = useState(true), [companiesLoading, setCompaniesLoading] = useState(false), [companiesError, setCompaniesError] = useState('');
  const [registeredVehicles, setRegisteredVehicles] = useState<Lookup[]>([]), [vehiclesLoaded, setVehiclesLoaded] = useState(false), [vehiclesExpanded, setVehiclesExpanded] = useState(true), [vehiclesLoading, setVehiclesLoading] = useState(false), [vehiclesError, setVehiclesError] = useState('');
  const [editVehicleId, setEditVehicleId] = useState<number | null>(null), [editVehicleName, setEditVehicleName] = useState(''), [editVehicleType, setEditVehicleType] = useState('HOURS'), [editVehicleCompanyId, setEditVehicleCompanyId] = useState(0), [editVehicleDate, setEditVehicleDate] = useState(''), [editVehicleMonthlyRental, setEditVehicleMonthlyRental] = useState(''), [editVehicleBusy, setEditVehicleBusy] = useState(false), [editVehicleError, setEditVehicleError] = useState('');
  function clearStaffDetails() {
    setAadhaarNumber(''); setAadhaarImage(null); setBankAccountNumber(''); setBankIfscCode(''); setBankImage(null); setPanCardNumber(''); setPanCardImage(null);
  }
  function changeKind(nextKind: string) {
    setKind(nextKind); setType(nextKind === 'machines' ? 'HOURS' : nextKind === 'persons' ? '' : 'OWN'); setStartDate(''); setMonthlyRental('');
    if (nextKind !== 'persons') clearStaffDetails();
  }
  async function uploadStaffImages(personId: number) {
    const documents: Array<[PersonDocumentType, File | null]> = [['AADHAAR', aadhaarImage], ['BANK', bankImage], ['PAN', panCardImage]];
    for (const [documentType, file] of documents) if (file) await uploadPersonDocument(personId, documentType, file);
  }
  async function save(e: FormEvent<HTMLFormElement>) {
    e.preventDefault(); setBusy(true); setError('');
    const form = e.currentTarget;
    try {
      const selectedCompany = m.companies.find(company => company.id === companyId);
      const created = await api<Lookup>(`masters/${kind}`, 'POST', { name, type, companyId, projectId, startDate: ['companies', 'machines', 'projects', 'persons'].includes(kind) && startDate ? startDate : null, aadhaarNumber, bankAccountNumber, bankIfscCode, panCardNumber, monthlyRentalAmount: kind === 'machines' && selectedCompany?.type === 'VENDOR' && monthlyRental.trim() ? Number(monthlyRental) : null });
      if (kind === 'persons') await uploadStaffImages(created.id);
      form.reset(); setName(''); setStartDate(''); setMonthlyRental(''); setType(kind === 'machines' ? 'HOURS' : kind === 'persons' ? '' : 'OWN'); clearStaffDetails(); await refresh();
    }
    catch (e) { setError((e as Error).message); } finally { setBusy(false); }
  }
  async function loadRegisteredCompanies() {
    setCompaniesLoading(true); setCompaniesError('');
    try { setRegisteredCompanies(await api<Lookup[]>('masters/companies')); setCompaniesLoaded(true); setCompaniesExpanded(true); }
    catch (e) { setCompaniesError((e as Error).message); } finally { setCompaniesLoading(false); }
  }
  async function loadRegisteredVehicles() {
    setVehiclesLoading(true); setVehiclesError('');
    try { setRegisteredVehicles(await api<Lookup[]>('masters/machines')); setVehiclesLoaded(true); setVehiclesExpanded(true); }
    catch (e) { setVehiclesError((e as Error).message); } finally { setVehiclesLoading(false); }
  }
  async function saveCompanyEdit() {
    if (editCompanyId === null) return; setEditBusy(true); setEditError('');
    try { await api(`masters/companies/${editCompanyId}`, 'PUT', { name: editCompanyName, type: editCompanyType, startDate: editCompanyDate || null }); setEditCompanyId(null); await refresh(); if (companiesLoaded) await loadRegisteredCompanies(); }
    catch (e) { setEditError((e as Error).message); } finally { setEditBusy(false); }
  }
  async function deleteCompany(companyRecord: Lookup) {
    if (!window.confirm(`Deactivate ${companyRecord.name}? Historical records will be preserved.`)) return;
    setDeleteCompanyId(companyRecord.id); setError('');
    try { await api(`masters/companies/${companyRecord.id}`, 'DELETE'); setRegisteredCompanies(previous => previous.filter(company => company.id !== companyRecord.id)); if (editCompanyId === companyRecord.id) setEditCompanyId(null); await refresh(); if (companiesLoaded) await loadRegisteredCompanies(); }
    catch (e) { setError((e as Error).message); } finally { setDeleteCompanyId(null); }
  }
  async function saveVehicleEdit() {
    if (editVehicleId === null) return; setEditVehicleBusy(true); setEditVehicleError('');
    try { const selectedCompany = m.companies.find(company => company.id === editVehicleCompanyId); await api(`masters/machines/${editVehicleId}`, 'PUT', { name: editVehicleName, type: editVehicleType, companyId: editVehicleCompanyId, startDate: editVehicleDate || null, monthlyRentalAmount: selectedCompany?.type === 'VENDOR' && editVehicleMonthlyRental.trim() ? Number(editVehicleMonthlyRental) : null }); setEditVehicleId(null); await refresh(); if (vehiclesLoaded) await loadRegisteredVehicles(); }
    catch (e) { setEditVehicleError((e as Error).message); } finally { setEditVehicleBusy(false); }
  }
  function changeMachineCompany(nextId: number) {
    const previous = m.companies.find(company => company.id === companyId);
    const next = m.companies.find(company => company.id === nextId);
    if (previous?.type === 'VENDOR' && next?.type !== 'VENDOR' && monthlyRental.trim() && !window.confirm('Changing away from this Vendor will remove the monthly rental amount. Continue?')) return;
    setCompanyId(nextId); if (next?.type !== 'VENDOR') setMonthlyRental('');
  }
  function changeEditVehicleCompany(nextId: number) {
    const previous = m.companies.find(company => company.id === editVehicleCompanyId);
    const next = m.companies.find(company => company.id === nextId);
    if (previous?.type === 'VENDOR' && next?.type !== 'VENDOR' && editVehicleMonthlyRental.trim() && !window.confirm('Changing away from this Vendor will remove the monthly rental amount. Continue?')) return;
    setEditVehicleCompanyId(nextId); if (next?.type !== 'VENDOR') setEditVehicleMonthlyRental('');
  }
  async function deleteVehicle(vehicle: Lookup) {
    if (!window.confirm(`Deactivate ${vehicle.name}? Historical records will be preserved.`)) return;
    setVehiclesError('');
    try { await api(`masters/machines/${vehicle.id}`, 'DELETE'); if (editVehicleId === vehicle.id) setEditVehicleId(null); await refresh(); if (vehiclesLoaded) await loadRegisteredVehicles(); }
    catch (e) { setVehiclesError((e as Error).message); }
  }
  const ownershipLabel = (value?: string) => value === 'OWN' ? 'Own' : value === 'VENDOR' ? 'Vendor' : 'Other company';
  return <><section className="panel"><h2>Register</h2><p>Create the owning company first, then its vehicles. Add a project and location before entering a DPR.</p>{error && <p role="alert" className="notice error">{error}</p>}
    <form onSubmit={save} data-dirty={Boolean(name)}><fieldset disabled={busy}><div className="form-grid"><label>Record type<select value={kind} onChange={e => changeKind(e.target.value)}>{[['companies', 'Company'], ['machines', 'Vehicle'], ['projects', 'Project'], ['locations', 'Location'], ['recorders', 'Recorder (no login)'], ['persons', 'Staff']].map(([v, label]) => <option key={v} value={v}>{label}</option>)}</select></label>
      <label>{kind === 'machines' ? 'Vehicle number / name' : kind === 'locations' ? 'Location (chainage or name)' : 'Name'}<input required maxLength={200} placeholder={kind === 'locations' ? '39+700 or 36 BA' : undefined} value={name} onChange={e => setName(e.target.value)} /></label>
      {['companies', 'machines', 'projects', 'persons'].includes(kind) && <label>Starting date<input type="date" required value={startDate} onChange={e => setStartDate(e.target.value)} /></label>}
      {kind === 'locations' && <p>Register chainages such as 39+700, or named places such as 36 BA. Add any number of points or sections in each DPR entry; choose LHS/RHS there.</p>}
      {kind === 'companies' && <label>Ownership<select value={type} onChange={e => setType(e.target.value)}><option value="OWN">Our own company</option><option value="EXTERNAL">Other company</option><option value="VENDOR">Vendor</option></select></label>}
      {kind === 'persons' && <label>Role<input required maxLength={100} placeholder="e.g. Site Manager" value={type} onChange={e => setType(e.target.value)} /></label>}
      {kind === 'machines' && <><label>Owning company<select required value={companyId || ''} onChange={e => changeMachineCompany(Number(e.target.value))}><option value="">Select company</option>{m.companies.map(company => <option key={company.id} value={company.id}>{company.name} — {ownershipLabel(company.type)}</option>)}</select></label><label>Measurement<select value={type} onChange={e => setType(e.target.value)}><option value="HOURS">Hours</option><option value="KM">Kilometres</option></select></label>{m.companies.find(company => company.id === companyId)?.type === 'VENDOR' && <label>Monthly rental amount<input type="number" min="0" step="0.01" required value={monthlyRental} onChange={e => setMonthlyRental(e.target.value)} /></label>}</>}
      {kind === 'locations' && <label>Project<select required value={projectId || ''} onChange={e => setProjectId(Number(e.target.value))}><Options items={m.projects} /></select></label>}</div>
      {kind === 'persons' && <div className="staff-optional-groups">
        <section className="staff-detail-group"><h3>Aadhaar details <span>Optional</span></h3><div className="form-grid"><label>Aadhaar number<input maxLength={50} inputMode="numeric" value={aadhaarNumber} onChange={e => setAadhaarNumber(e.target.value)} /></label><label>Aadhaar image<input type="file" accept="image/jpeg,image/png,image/webp,image/gif" onChange={e => setAadhaarImage(e.target.files?.[0] || null)} /></label></div></section>
        <section className="staff-detail-group"><h3>Bank details <span>Optional</span></h3><div className="form-grid"><label>Account number<input maxLength={50} value={bankAccountNumber} onChange={e => setBankAccountNumber(e.target.value)} /></label><label>IFSC code<input maxLength={20} value={bankIfscCode} onChange={e => setBankIfscCode(e.target.value)} /></label><label>Bank document image<input type="file" accept="image/jpeg,image/png,image/webp,image/gif" onChange={e => setBankImage(e.target.files?.[0] || null)} /></label></div></section>
        <section className="staff-detail-group"><h3>PAN card details <span>Optional</span></h3><div className="form-grid"><label>PAN card number<input maxLength={50} value={panCardNumber} onChange={e => setPanCardNumber(e.target.value)} /></label><label>PAN card image<input type="file" accept="image/jpeg,image/png,image/webp,image/gif" onChange={e => setPanCardImage(e.target.files?.[0] || null)} /></label></div></section>
      </div>}
      <button className="primary">Save record</button></fieldset></form></section>
    <section className="panel"><div className="registered-companies-actions"><button type="button" className="registered-companies-button" onClick={() => void loadRegisteredCompanies()}>{companiesLoading ? 'Loading companies...' : 'Registered companies'}</button>{companiesLoaded && <button type="button" onClick={() => setCompaniesExpanded(value => !value)}>{companiesExpanded ? 'Collapse' : 'Expand'}</button>}</div>{companiesError && <p role="alert" className="notice error">{companiesError}</p>}{companiesLoaded && companiesExpanded && <div className="table-scroll"><table><thead><tr><th>Company</th><th>Ownership</th><th>Starting date</th><th>Edit</th></tr></thead><tbody>{registeredCompanies.map(companyRecord => editCompanyId === companyRecord.id ? <tr key={companyRecord.id} className="inline-company-edit"><td><input aria-label={`Edit company name ${companyRecord.id}`} required maxLength={200} value={editCompanyName} onChange={e => setEditCompanyName(e.target.value)} /></td><td><select aria-label={`Edit ownership ${companyRecord.id}`} value={editCompanyType} onChange={e => setEditCompanyType(e.target.value)}><option value="OWN">Our own company</option><option value="EXTERNAL">Other company</option><option value="VENDOR">Vendor</option></select></td><td><input aria-label={`Edit start date ${companyRecord.id}`} type="date" value={editCompanyDate} onChange={e => setEditCompanyDate(e.target.value)} /></td><td><button type="button" className="primary" disabled={editBusy} onClick={() => void saveCompanyEdit()}>Save</button> <button type="button" disabled={editBusy} onClick={() => setEditCompanyId(null)}>Cancel</button>{editError && <p role="alert" className="notice error">{editError}</p>}</td></tr> : <tr key={companyRecord.id}><td>{companyRecord.name}</td><td>{ownershipLabel(companyRecord.type)}</td><td>{companyRecord.startDate || 'Not recorded'}</td><td><button type="button" onClick={() => { setEditCompanyId(companyRecord.id); setEditCompanyName(companyRecord.name); setEditCompanyType(companyRecord.type || 'EXTERNAL'); setEditCompanyDate(companyRecord.startDate || ''); setEditError(''); }}>Edit</button> <button type="button" disabled={deleteCompanyId === companyRecord.id} onClick={() => void deleteCompany(companyRecord)}>{deleteCompanyId === companyRecord.id ? 'Deleting...' : 'Delete'}</button></td></tr>)}</tbody></table></div>}{companiesLoaded && companiesExpanded && registeredCompanies.length === 0 && <p className="empty">No companies registered yet.</p>}</section>
    <section className="panel"><div className="registered-companies-actions"><button type="button" className="registered-companies-button" onClick={() => void loadRegisteredVehicles()}>{vehiclesLoading ? 'Loading vehicles...' : 'Registered vehicles'}</button>{vehiclesLoaded && <button type="button" onClick={() => setVehiclesExpanded(value => !value)}>{vehiclesExpanded ? 'Collapse' : 'Expand'}</button>}</div>{vehiclesError && <p role="alert" className="notice error">{vehiclesError}</p>}{vehiclesLoaded && vehiclesExpanded && <div className="table-scroll"><table><thead><tr><th>Vehicle</th><th>Company name</th><th>Ownership</th><th>Starting date</th><th>Measurement</th><th>Edit</th></tr></thead><tbody>{registeredVehicles.map(vehicle => { const owner = m.companies.find(c => c.id === vehicle.companyId); return editVehicleId === vehicle.id ? <tr key={vehicle.id} className="inline-company-edit"><td><input aria-label={`Edit vehicle name ${vehicle.id}`} required value={editVehicleName} onChange={e => setEditVehicleName(e.target.value)} /></td><td><select aria-label={`Edit vehicle owner ${vehicle.id}`} value={editVehicleCompanyId || ''} onChange={e => setEditVehicleCompanyId(Number(e.target.value))}><Options items={m.companies} /></select></td><td>{ownershipLabel(owner?.type)}</td><td><input aria-label={`Edit vehicle start date ${vehicle.id}`} type="date" value={editVehicleDate} onChange={e => setEditVehicleDate(e.target.value)} /></td><td><select aria-label={`Edit vehicle measurement ${vehicle.id}`} value={editVehicleType} onChange={e => setEditVehicleType(e.target.value)}><option value="HOURS">Hours</option><option value="KM">Kilometres</option></select></td><td><button type="button" className="primary" disabled={editVehicleBusy} onClick={() => void saveVehicleEdit()}>Save</button> <button type="button" disabled={editVehicleBusy} onClick={() => setEditVehicleId(null)}>Cancel</button>{editVehicleError && <p role="alert" className="notice error">{editVehicleError}</p>}</td></tr> : <tr key={vehicle.id}><td>{vehicle.name}</td><td>{owner?.name || 'Not recorded'}</td><td>{ownershipLabel(owner?.type)}</td><td>{vehicle.startDate || 'Not recorded'}</td><td>{vehicle.type}</td><td><button type="button" onClick={() => { setEditVehicleId(vehicle.id); setEditVehicleName(vehicle.name); setEditVehicleType(vehicle.type || 'HOURS'); setEditVehicleCompanyId(vehicle.companyId || 0); setEditVehicleDate(vehicle.startDate || ''); setEditVehicleError(''); }}>Edit</button> <button type="button" onClick={() => void deleteVehicle(vehicle)}>Delete</button></td></tr>; })}</tbody></table></div>}{vehiclesLoaded && registeredVehicles.length === 0 && <p className="empty">No vehicles registered yet.</p>}</section><MasterRegisters m={m} />;</>
}

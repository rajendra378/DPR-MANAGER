import { useEffect, useState } from 'react';
import type { FormEvent } from 'react';
import { api, tableScrollClass } from './operationsApi';
import type { Masters } from './operationsApi';
import { csvFileName, downloadCsv } from './csvExport';

type VehicleRecord = {
  id: number; recordType: string; machineId: number; machineName: string; maintenanceDate: string | null; registeredStartDate: string | null; endDate: string | null; rentalAmount: number | null;
  maintenanceType: string | null; issueDescription: string | null; workPerformed: string | null; partsCost: number | null; labourCost: number | null; workshop: string | null; notes: string | null;
};
type VehicleRecordList = { items: VehicleRecord[]; totalAmount: number; activeRentalCount: number };
const currency = (value: number | null | undefined) => value == null ? '—' : value.toLocaleString('en-IN', { style: 'currency', currency: 'INR', minimumFractionDigits: 2, maximumFractionDigits: 2 });

export function VehicleRecords({ m, readOnly = false }: { m: Masters; readOnly?: boolean }) {
  const [recordType, setRecordType] = useState('MAINTENANCE'), [machineId, setMachineId] = useState(m.machines[0]?.id || 0), [maintenanceDate, setMaintenanceDate] = useState('');
  const [endDate, setEndDate] = useState(''), [rentalAmount, setRentalAmount] = useState('');
  const [maintenanceType, setMaintenanceType] = useState(''), [issueDescription, setIssueDescription] = useState(''), [workPerformed, setWorkPerformed] = useState(''), [partsCost, setPartsCost] = useState(''), [labourCost, setLabourCost] = useState(''), [workshop, setWorkshop] = useState(''), [notes, setNotes] = useState('');
  const [filterMachineId, setFilterMachineId] = useState(''), [filterType, setFilterType] = useState(''), [filterFromDate, setFilterFromDate] = useState(''), [filterToDate, setFilterToDate] = useState(''), [filterActive, setFilterActive] = useState('');
  const [result, setResult] = useState<VehicleRecordList | null>(null), [editingId, setEditingId] = useState<number | null>(null);
  const [loading, setLoading] = useState(false), [saving, setSaving] = useState(false), [exporting, setExporting] = useState(false), [error, setError] = useState(''), [message, setMessage] = useState('');
  const selectedMachine = m.machines.find(machine => machine.id === machineId);

  async function loadRecords() {
    setLoading(true); setError('');
    try {
      const query = new URLSearchParams();
      if (filterMachineId) query.set('machineId', filterMachineId);
      if (filterType) query.set('recordType', filterType);
      if (filterFromDate) query.set('fromDate', filterFromDate);
      if (filterToDate) query.set('toDate', filterToDate);
      if (filterActive) query.set('activeRental', filterActive);
      setResult(await api<VehicleRecordList>(`vehicle-records?${query.toString()}`));
    } catch (e) { setError((e as Error).message); } finally { setLoading(false); }
  }
  useEffect(() => { void loadRecords(); }, []);
  function optional(value: string) { return value.trim() ? Number(value) : null; }
  function resetForm() {
    setEditingId(null); setRecordType('MAINTENANCE'); setMaintenanceDate(''); setEndDate(''); setRentalAmount(''); setMaintenanceType(''); setIssueDescription(''); setWorkPerformed(''); setPartsCost(''); setLabourCost(''); setWorkshop(''); setNotes('');
  }
  function changeType(next: string) {
    setRecordType(next); setEndDate(''); setRentalAmount(''); setMaintenanceType(''); setIssueDescription(''); setWorkPerformed(''); setPartsCost(''); setLabourCost(''); setWorkshop(''); setMaintenanceDate('');
  }
  function edit(record: VehicleRecord) {
    setEditingId(record.id); setRecordType(record.recordType); setMachineId(record.machineId); setMaintenanceDate(record.maintenanceDate || ''); setEndDate(record.endDate || ''); setRentalAmount(record.rentalAmount == null ? '' : String(record.rentalAmount)); setMaintenanceType(record.maintenanceType || ''); setIssueDescription(record.issueDescription || ''); setWorkPerformed(record.workPerformed || ''); setPartsCost(record.partsCost == null ? '' : String(record.partsCost)); setLabourCost(record.labourCost == null ? '' : String(record.labourCost)); setWorkshop(record.workshop || ''); setNotes(record.notes || ''); setError(''); setMessage(''); window.scrollTo({ top: 0, behavior: 'smooth' });
  }
  async function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault(); setSaving(true); setError(''); setMessage('');
    const body = recordType === 'MAINTENANCE'
      ? { recordType, machineId: Number(machineId), maintenanceDate: maintenanceDate || null, endDate: null, rentalAmount: null, maintenanceType, issueDescription, workPerformed, partsCost: optional(partsCost), labourCost: optional(labourCost), workshop, notes }
      : { recordType, machineId: Number(machineId), maintenanceDate: null, endDate: endDate || null, rentalAmount: optional(rentalAmount), maintenanceType: null, issueDescription: null, workPerformed: null, partsCost: null, labourCost: null, workshop: null, notes };
    try { await api<VehicleRecord>(editingId ? `vehicle-records/${editingId}` : 'vehicle-records', editingId ? 'PUT' : 'POST', body); setMessage(editingId ? 'Vehicle record updated.' : 'Vehicle record saved.'); resetForm(); await loadRecords(); }
    catch (e) { setError((e as Error).message); } finally { setSaving(false); }
  }
  function exportRecords() {
    if (!result || result.items.length === 0) { setMessage('There are no vehicle records matching the current filters to export.'); return; }
    setExporting(true); setMessage('');
    const maintenanceHeaders = ['Vehicle', 'Record type', 'Maintenance date', 'Maintenance type', 'Issue description', 'Work performed', 'Parts cost', 'Labour cost', 'Workshop', 'Notes'];
    const rentalHeaders = ['Vehicle', 'Record type', 'Registered starting date', 'Ending date', 'Rental amount', 'Notes'];
    const mixedHeaders = ['Vehicle', 'Record type', 'Maintenance date', 'Maintenance type', 'Issue description', 'Work performed', 'Parts cost', 'Labour cost', 'Workshop', 'Registered starting date', 'Ending date', 'Rental amount', 'Notes'];
    const allMaintenance = result.items.every(record => record.recordType === 'MAINTENANCE');
    const allRental = result.items.every(record => record.recordType === 'RENTAL_USAGE');
    const headers = allMaintenance ? maintenanceHeaders : allRental ? rentalHeaders : mixedHeaders;
    const rows = result.items.map(record => {
      const type = record.recordType === 'MAINTENANCE' ? 'Maintenance' : 'Rental / Usage';
      const maintenanceValues = [record.machineName, type, record.maintenanceDate || '—', record.maintenanceType || '—', record.issueDescription || '—', record.workPerformed || '—', currency(record.partsCost), currency(record.labourCost), record.workshop || '—', record.notes || '—'];
      const rentalValues = [record.machineName, type, record.registeredStartDate || '—', record.endDate || 'Active', currency(record.rentalAmount), record.notes || '—'];
      return allMaintenance ? maintenanceValues : allRental ? rentalValues : [record.machineName, type, record.maintenanceDate || '—', record.maintenanceType || '—', record.issueDescription || '—', record.workPerformed || '—', currency(record.partsCost), currency(record.labourCost), record.workshop || '—', record.registeredStartDate || '—', record.endDate || (record.recordType === 'RENTAL_USAGE' ? 'Active' : '—'), currency(record.rentalAmount), record.notes || '—'];
    });
    const fileName = filterFromDate && filterToDate ? csvFileName('vehicle-records', filterFromDate, filterToDate) : 'vehicle-records-filtered.csv';
    downloadCsv(fileName, [headers, ...rows]);
    setMessage('Vehicle records CSV exported.'); setExporting(false);
  }
  return <>
    <section className="panel vehicle-records-panel"><div className="section-heading"><div><h2>{editingId ? 'Edit vehicle record' : 'Vehicle records'}</h2><p>Record maintenance or a rental period. Only fields relevant to the selected record type are shown.</p></div></div>
      <form onSubmit={save}><fieldset disabled={saving || readOnly}><div className="form-grid"><label>Record type<select value={recordType} onChange={e => changeType(e.target.value)}><option value="MAINTENANCE">Maintenance</option><option value="RENTAL_USAGE">Rental / Usage</option></select></label><label>Vehicle<select required value={machineId || ''} onChange={e => setMachineId(Number(e.target.value))}><option value="">Select vehicle</option>{m.machines.map(machine => <option key={machine.id} value={machine.id}>{machine.name}</option>)}</select></label>
        {recordType === 'MAINTENANCE' ? <label>Maintenance date<input type="date" required value={maintenanceDate} onChange={e => setMaintenanceDate(e.target.value)} /></label> : <><label>Starting date from Setup<input type="date" readOnly value={selectedMachine?.startDate || ''} placeholder="Register a starting date in Setup" /></label><label>Ending date (optional)<input type="date" min={selectedMachine?.startDate || undefined} value={endDate} onChange={e => setEndDate(e.target.value)} /></label><label>Rental amount (optional)<input type="number" min="0" step="0.01" value={rentalAmount} onChange={e => setRentalAmount(e.target.value)} /></label></>}
      </div>
      {recordType === 'RENTAL_USAGE' && !selectedMachine?.startDate && <p className="notice warning" role="alert">This vehicle has no starting date. Add it in Setup before creating a rental/usage record.</p>}
      {recordType === 'MAINTENANCE' && <div className="form-grid vehicle-maintenance-fields"><label>Maintenance type (optional)<input maxLength={100} value={maintenanceType} onChange={e => setMaintenanceType(e.target.value)} /></label><label>Issue description (optional)<input maxLength={500} value={issueDescription} onChange={e => setIssueDescription(e.target.value)} /></label><label>Work performed (optional)<input maxLength={500} value={workPerformed} onChange={e => setWorkPerformed(e.target.value)} /></label><label>Parts cost (optional)<input type="number" min="0" step="0.01" value={partsCost} onChange={e => setPartsCost(e.target.value)} /></label><label>Labour cost (optional)<input type="number" min="0" step="0.01" value={labourCost} onChange={e => setLabourCost(e.target.value)} /></label><label>Workshop (optional)<input maxLength={200} value={workshop} onChange={e => setWorkshop(e.target.value)} /></label></div>}
      <label>Notes (optional)<textarea maxLength={2000} value={notes} onChange={e => setNotes(e.target.value)} /></label><div className="expense-form-actions"><button className="primary" disabled={saving || readOnly || (recordType === 'RENTAL_USAGE' && !selectedMachine?.startDate)}>{saving ? 'Saving...' : editingId ? 'Update record' : 'Save record'}</button>{editingId && <button type="button" disabled={saving || readOnly} onClick={resetForm}>Cancel edit</button>}</div></fieldset></form>
      {error && <p className="notice error" role="alert">{error}</p>}{message && <p className="notice" role="status">{message}</p>}
    </section>
    <section className="panel vehicle-records-list-panel"><div className="section-heading"><div><h2>Saved vehicle records</h2><p>Maintenance and rental-period records are kept separate from Diesel and DPR usage readings.</p></div><div className="smart-report-actions"><button type="button" onClick={() => void loadRecords()}>{loading ? 'Loading...' : 'Apply filters'}</button><button type="button" disabled={exporting} onClick={exportRecords}>{exporting ? 'Preparing...' : 'Export CSV'}</button></div></div>
      <div className="form-grid"><label>Vehicle<select value={filterMachineId} onChange={e => setFilterMachineId(e.target.value)}><option value="">All vehicles</option>{m.machines.map(machine => <option key={machine.id} value={machine.id}>{machine.name}</option>)}</select></label><label>Record type<select value={filterType} onChange={e => setFilterType(e.target.value)}><option value="">All types</option><option value="MAINTENANCE">Maintenance</option><option value="RENTAL_USAGE">Rental / Usage</option></select></label><label>From date<input type="date" value={filterFromDate} onChange={e => setFilterFromDate(e.target.value)} /></label><label>To date<input type="date" value={filterToDate} onChange={e => setFilterToDate(e.target.value)} /></label><label>Rental status<select value={filterActive} onChange={e => setFilterActive(e.target.value)}><option value="">All rentals</option><option value="true">Active rentals</option><option value="false">Completed / other</option></select></label></div>
      <p className="expense-total"><strong>Total recorded amount: {currency(result?.totalAmount || 0)} · Active rentals: {result?.activeRentalCount || 0}</strong></p>
      {result && result.items.length ? <div className={tableScrollClass(result.items.length)}><table className="expenses-table"><thead><tr><th>Date</th><th>Type</th><th>Vehicle</th><th>Ending date</th><th>Amount</th><th>Details</th>{!readOnly && <th>Edit</th>}</tr></thead><tbody>{result.items.map(record => <tr key={record.id}><td>{record.recordType === 'MAINTENANCE' ? record.maintenanceDate : record.registeredStartDate}</td><td>{record.recordType === 'RENTAL_USAGE' ? 'Rental / Usage' : 'Maintenance'}</td><td>{record.machineName}</td><td>{record.recordType === 'RENTAL_USAGE' ? record.endDate || 'Active' : '—'}</td><td className="numeric">{record.recordType === 'RENTAL_USAGE' ? currency(record.rentalAmount) : currency((record.partsCost || 0) + (record.labourCost || 0))}</td><td className="preserve-text">{record.maintenanceType || (record.recordType === 'RENTAL_USAGE' ? 'Rental period' : '—')}{record.issueDescription && <small className="block">{record.issueDescription}</small>}{record.notes && <small className="block">{record.notes}</small>}</td>{!readOnly && <td><button type="button" onClick={() => edit(record)}>Edit</button></td>}</tr>)}</tbody></table></div> : <p className="empty">{result ? 'No vehicle records found for these filters.' : 'Loading vehicle records...'}</p>}
    </section>
  </>;
}

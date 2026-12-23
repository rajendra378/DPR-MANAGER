import { useEffect, useState } from 'react';
import type { FormEvent } from 'react';
import { api } from './operationsApi';
import type { Lookup, Masters } from './operationsApi';

type VehicleContract = { id: number; machineId: number; vendorName: string; startDate: string; endDate: string | null; monthlyRent: number; billingBasis: string };
type VehicleRecord = {
  id: number; recordType: string; machineId: number; machineName: string; measurementType: string; hireContractId: number | null; rentalVendor: string | null;
  startDate: string; endDate: string | null; startingMeter: number; endingMeter: number | null; meterUsage: number | null; rentalDurationDays: number | null;
  rentalAmount: number | null; dieselQuantity: number | null; dieselRate: number | null; dieselCost: number | null; dieselEfficiency: number | null;
  contractRentalCost: number | null; totalOperatingCost: number | null; maintenanceType: string | null; issueDescription: string | null; workPerformed: string | null;
  partsCost: number | null; labourCost: number | null; workshop: string | null; nextServiceDate: string | null; notes: string | null;
};
type VehicleRecordList = { items: VehicleRecord[]; totalOperatingCost: number; activeRentalCount: number };
const currency = (value: number | null | undefined) => value == null ? '—' : value.toLocaleString('en-IN', { style: 'currency', currency: 'INR', minimumFractionDigits: 2, maximumFractionDigits: 2 });
const number = (value: number | null | undefined) => value == null ? '—' : value.toLocaleString(undefined, { maximumFractionDigits: 3 });

export function VehicleRecords({ m }: { m: Masters }) {
  const [recordType, setRecordType] = useState('RENTAL_USAGE'), [machineId, setMachineId] = useState(m.machines[0]?.id || 0), [hireContractId, setHireContractId] = useState('');
  const [startDate, setStartDate] = useState(''), [endDate, setEndDate] = useState(''), [startingMeter, setStartingMeter] = useState(''), [endingMeter, setEndingMeter] = useState('');
  const [rentalAmount, setRentalAmount] = useState(''), [dieselQuantity, setDieselQuantity] = useState(''), [dieselRate, setDieselRate] = useState(''), [dieselCost, setDieselCost] = useState('');
  const [maintenanceType, setMaintenanceType] = useState(''), [issueDescription, setIssueDescription] = useState(''), [workPerformed, setWorkPerformed] = useState(''), [partsCost, setPartsCost] = useState(''), [labourCost, setLabourCost] = useState(''), [workshop, setWorkshop] = useState(''), [nextServiceDate, setNextServiceDate] = useState(''), [notes, setNotes] = useState('');
  const [contracts, setContracts] = useState<VehicleContract[]>([]), [result, setResult] = useState<VehicleRecordList | null>(null), [editingId, setEditingId] = useState<number | null>(null);
  const [filterMachineId, setFilterMachineId] = useState(''), [filterType, setFilterType] = useState(''), [filterFromDate, setFilterFromDate] = useState(''), [filterToDate, setFilterToDate] = useState(''), [filterActive, setFilterActive] = useState('');
  const [loading, setLoading] = useState(false), [saving, setSaving] = useState(false), [error, setError] = useState(''), [message, setMessage] = useState('');

  useEffect(() => {
    if (recordType !== 'RENTAL_USAGE' || !machineId) { setContracts([]); return; }
    api<VehicleContract[]>(`vehicle-records/contracts?machineId=${machineId}`).then(setContracts).catch(e => setError((e as Error).message));
  }, [recordType, machineId]);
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
    setEditingId(null); setRecordType('RENTAL_USAGE'); setHireContractId(''); setStartDate(''); setEndDate(''); setStartingMeter(''); setEndingMeter(''); setRentalAmount(''); setDieselQuantity(''); setDieselRate(''); setDieselCost(''); setMaintenanceType(''); setIssueDescription(''); setWorkPerformed(''); setPartsCost(''); setLabourCost(''); setWorkshop(''); setNextServiceDate(''); setNotes('');
  }
  function edit(record: VehicleRecord) {
    setEditingId(record.id); setRecordType(record.recordType); setMachineId(record.machineId); setHireContractId(record.hireContractId ? String(record.hireContractId) : ''); setStartDate(record.startDate); setEndDate(record.endDate || ''); setStartingMeter(String(record.startingMeter)); setEndingMeter(record.endingMeter == null ? '' : String(record.endingMeter)); setRentalAmount(record.rentalAmount == null ? '' : String(record.rentalAmount)); setDieselQuantity(record.dieselQuantity == null ? '' : String(record.dieselQuantity)); setDieselRate(record.dieselRate == null ? '' : String(record.dieselRate)); setDieselCost(record.dieselCost == null ? '' : String(record.dieselCost)); setMaintenanceType(record.maintenanceType || ''); setIssueDescription(record.issueDescription || ''); setWorkPerformed(record.workPerformed || ''); setPartsCost(record.partsCost == null ? '' : String(record.partsCost)); setLabourCost(record.labourCost == null ? '' : String(record.labourCost)); setWorkshop(record.workshop || ''); setNextServiceDate(record.nextServiceDate || ''); setNotes(record.notes || ''); setError(''); setMessage(''); window.scrollTo({ top: 0, behavior: 'smooth' });
  }
  async function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault(); setSaving(true); setError(''); setMessage('');
    const body = { recordType, machineId: Number(machineId), hireContractId: hireContractId ? Number(hireContractId) : null, startDate: startDate || null, endDate: endDate || null, startingMeter: optional(startingMeter), endingMeter: optional(endingMeter), rentalAmount: optional(rentalAmount), dieselQuantity: optional(dieselQuantity), dieselRate: optional(dieselRate), dieselCost: optional(dieselCost), maintenanceType, issueDescription, workPerformed, partsCost: optional(partsCost), labourCost: optional(labourCost), workshop, nextServiceDate: nextServiceDate || null, notes };
    try { await api<VehicleRecord>(editingId ? `vehicle-records/${editingId}` : 'vehicle-records', editingId ? 'PUT' : 'POST', body); setMessage(editingId ? 'Vehicle record updated.' : 'Vehicle record saved.'); resetForm(); await loadRecords(); }
    catch (e) { setError((e as Error).message); } finally { setSaving(false); }
  }
  return <>
    <section className="panel vehicle-records-panel"><div className="section-heading"><div><h2>{editingId ? 'Edit vehicle record' : 'Vehicle records'}</h2><p>Record maintenance and rental usage without forcing fields that do not apply to the selected record type.</p></div></div>
      <form onSubmit={save}><div className="form-grid"><label>Record type<select value={recordType} onChange={e => { setRecordType(e.target.value); setHireContractId(''); }}><option value="MAINTENANCE">Maintenance</option><option value="RENTAL_USAGE">Rental / Usage</option></select></label><label>Vehicle<select required value={machineId || ''} onChange={e => { setMachineId(Number(e.target.value)); setHireContractId(''); }}><option value="">Select vehicle</option>{m.machines.map(machine => <option key={machine.id} value={machine.id}>{machine.name}</option>)}</select></label>{recordType === 'RENTAL_USAGE' && <label>Hire contract (optional)<select value={hireContractId} onChange={e => setHireContractId(e.target.value)}><option value="">No linked contract</option>{contracts.map(contract => <option key={contract.id} value={contract.id}>{contract.vendorName} · {contract.billingBasis} · {contract.startDate}</option>)}</select></label>}<label>Start date<input type="date" required value={startDate} onChange={e => setStartDate(e.target.value)} /></label><label>End date (optional)<input type="date" value={endDate} onChange={e => setEndDate(e.target.value)} /></label><label>Starting meter<input required type="number" min="0" step="0.001" value={startingMeter} onChange={e => setStartingMeter(e.target.value)} /></label><label>Ending meter (optional)<input type="number" min="0" step="0.001" value={endingMeter} onChange={e => setEndingMeter(e.target.value)} /></label><label>Rental amount (optional)<input type="number" min="0" step="0.01" value={rentalAmount} onChange={e => setRentalAmount(e.target.value)} /></label><label>Diesel quantity (optional)<input type="number" min="0" step="0.001" value={dieselQuantity} onChange={e => setDieselQuantity(e.target.value)} /></label><label>Diesel rate (optional)<input type="number" min="0" step="0.01" value={dieselRate} onChange={e => setDieselRate(e.target.value)} /></label><label>Diesel cost (optional)<input type="number" min="0" step="0.01" value={dieselCost} onChange={e => setDieselCost(e.target.value)} /></label></div>
        {recordType === 'MAINTENANCE' && <div className="form-grid vehicle-maintenance-fields"><label>Maintenance type (optional)<input maxLength={100} value={maintenanceType} onChange={e => setMaintenanceType(e.target.value)} /></label><label>Issue description (optional)<input maxLength={500} value={issueDescription} onChange={e => setIssueDescription(e.target.value)} /></label><label>Work performed (optional)<input maxLength={500} value={workPerformed} onChange={e => setWorkPerformed(e.target.value)} /></label><label>Parts cost (optional)<input type="number" min="0" step="0.01" value={partsCost} onChange={e => setPartsCost(e.target.value)} /></label><label>Labour cost (optional)<input type="number" min="0" step="0.01" value={labourCost} onChange={e => setLabourCost(e.target.value)} /></label><label>Workshop (optional)<input maxLength={200} value={workshop} onChange={e => setWorkshop(e.target.value)} /></label><label>Next service date (optional)<input type="date" value={nextServiceDate} onChange={e => setNextServiceDate(e.target.value)} /></label></div>}
        <label>Notes (optional)<textarea maxLength={2000} value={notes} onChange={e => setNotes(e.target.value)} /></label><div className="expense-form-actions"><button className="primary" disabled={saving}>{saving ? 'Saving...' : editingId ? 'Update record' : 'Save record'}</button>{editingId && <button type="button" disabled={saving} onClick={resetForm}>Cancel edit</button>}</div>
      </form>
      {error && <p className="notice error" role="alert">{error}</p>}{message && <p className="notice" role="status">{message}</p>}
    </section>
    <section className="panel vehicle-records-list-panel"><div className="section-heading"><div><h2>Saved vehicle records</h2><p>Calculated usage, rental duration, efficiency, and operating cost are read-only derived values.</p></div><button type="button" onClick={() => void loadRecords()}>{loading ? 'Loading...' : 'Apply filters'}</button></div>
      <div className="form-grid"><label>Vehicle<select value={filterMachineId} onChange={e => setFilterMachineId(e.target.value)}><option value="">All vehicles</option>{m.machines.map(machine => <option key={machine.id} value={machine.id}>{machine.name}</option>)}</select></label><label>Record type<select value={filterType} onChange={e => setFilterType(e.target.value)}><option value="">All types</option><option value="MAINTENANCE">Maintenance</option><option value="RENTAL_USAGE">Rental / Usage</option></select></label><label>From date<input type="date" value={filterFromDate} onChange={e => setFilterFromDate(e.target.value)} /></label><label>To date<input type="date" value={filterToDate} onChange={e => setFilterToDate(e.target.value)} /></label><label>Rental status<select value={filterActive} onChange={e => setFilterActive(e.target.value)}><option value="">All rentals</option><option value="true">Active rentals</option><option value="false">Completed / other</option></select></label></div>
      <p className="expense-total"><strong>Total operating cost: {currency(result?.totalOperatingCost || 0)} · Active rentals: {result?.activeRentalCount || 0}</strong></p>
      {result && result.items.length ? <div className="table-scroll"><table className="expenses-table"><thead><tr><th>Date</th><th>Type</th><th>Vehicle</th><th>Meter usage</th><th>Duration</th><th>Diesel efficiency</th><th>Operating cost</th><th>Details</th><th>Edit</th></tr></thead><tbody>{result.items.map(record => <tr key={record.id}><td>{record.startDate}</td><td>{record.recordType === 'RENTAL_USAGE' ? 'Rental / Usage' : 'Maintenance'}</td><td>{record.machineName}</td><td className="numeric">{number(record.meterUsage)} {record.measurementType.toLowerCase()}</td><td>{record.rentalDurationDays == null ? 'Active / not ended' : `${record.rentalDurationDays} day(s)`}</td><td className="numeric">{number(record.dieselEfficiency)}</td><td className="numeric">{currency(record.totalOperatingCost)}</td><td className="preserve-text">{record.maintenanceType || record.rentalVendor || '—'}{record.issueDescription && <small className="block">{record.issueDescription}</small>}{record.notes && <small className="block">{record.notes}</small>}</td><td><button type="button" onClick={() => edit(record)}>Edit</button></td></tr>)}</tbody></table></div> : <p className="empty">{result ? 'No vehicle records found for these filters.' : 'Loading vehicle records...'}</p>}
    </section>
  </>;
}

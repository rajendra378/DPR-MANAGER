import { useEffect, useMemo, useState } from 'react';
import type { FormEvent } from 'react';
import { api, tableScrollClass } from './operationsApi';
import type { Lookup, Masters } from './operationsApi';
import { csvFileName, downloadCsv } from './csvExport';

type LabourRecord = {
  id: number; labourDate: string; projectId: number; projectName: string; personId: number | null; personName: string | null;
  labourCategory: string | null; attendanceStatus: string; quantity: number; unit: string; rate: number; totalAmount: number;
  paymentStatus: string; notes: string | null; createdAt: string; updatedAt: string;
};
type LabourRecordList = { items: LabourRecord[]; totalAmount: number; totalQuantity: number };
const currency = (value: number) => value.toLocaleString('en-IN', { style: 'currency', currency: 'INR', minimumFractionDigits: 2, maximumFractionDigits: 2 });
const attendanceLabel = (value: string) => value === 'HALF_DAY' ? 'Half day' : value === 'ABSENT' ? 'Absent' : 'Present';
const paymentLabel = (value: string) => value === 'PARTIALLY_PAID' ? 'Partially paid' : value === 'PAID' ? 'Paid' : 'Unpaid';

export function LabourRecords({ m, readOnly = false }: { m: Masters; readOnly?: boolean }) {
  const [labourDate, setLabourDate] = useState(() => new Date().toISOString().slice(0, 10)), [projectId, setProjectId] = useState(''), [personId, setPersonId] = useState('');
  const [category, setCategory] = useState(''), [attendance, setAttendance] = useState('PRESENT'), [quantity, setQuantity] = useState('1'), [unit, setUnit] = useState('DAY'), [rate, setRate] = useState(''), [paymentStatus, setPaymentStatus] = useState('UNPAID'), [notes, setNotes] = useState('');
  const [filterFromDate, setFilterFromDate] = useState(''), [filterToDate, setFilterToDate] = useState(''), [filterProjectId, setFilterProjectId] = useState(''), [filterPersonId, setFilterPersonId] = useState(''), [filterCategory, setFilterCategory] = useState(''), [filterPaymentStatus, setFilterPaymentStatus] = useState('');
  const [result, setResult] = useState<LabourRecordList | null>(null), [editingId, setEditingId] = useState<number | null>(null);
  const [loading, setLoading] = useState(false), [saving, setSaving] = useState(false), [exporting, setExporting] = useState(false), [error, setError] = useState(''), [message, setMessage] = useState('');
  const calculatedTotal = useMemo(() => {
    const parsedQuantity = Number(quantity), parsedRate = Number(rate);
    return Number.isFinite(parsedQuantity) && Number.isFinite(parsedRate) ? Math.max(0, parsedQuantity) * Math.max(0, parsedRate) : 0;
  }, [quantity, rate]);

  async function loadRecords() {
    setLoading(true); setError('');
    try {
      const query = new URLSearchParams();
      if (filterFromDate) query.set('fromDate', filterFromDate);
      if (filterToDate) query.set('toDate', filterToDate);
      if (filterProjectId) query.set('projectId', filterProjectId);
      if (filterPersonId) query.set('personId', filterPersonId);
      if (filterCategory.trim()) query.set('category', filterCategory.trim());
      if (filterPaymentStatus) query.set('paymentStatus', filterPaymentStatus);
      setResult(await api<LabourRecordList>(`labour-records?${query}`));
    } catch (e) { setError((e as Error).message); } finally { setLoading(false); }
  }
  useEffect(() => { void loadRecords(); }, []);

  function resetForm() {
    setEditingId(null); setLabourDate(new Date().toISOString().slice(0, 10)); setProjectId(''); setPersonId(''); setCategory(''); setAttendance('PRESENT'); setQuantity('1'); setUnit('DAY'); setRate(''); setPaymentStatus('UNPAID'); setNotes('');
  }
  function edit(record: LabourRecord) {
    setEditingId(record.id); setLabourDate(record.labourDate); setProjectId(String(record.projectId)); setPersonId(record.personId ? String(record.personId) : ''); setCategory(record.labourCategory || ''); setAttendance(record.attendanceStatus); setQuantity(String(record.quantity)); setUnit(record.unit); setRate(String(record.rate)); setPaymentStatus(record.paymentStatus); setNotes(record.notes || ''); setError(''); setMessage(''); window.scrollTo({ top: 0, behavior: 'smooth' });
  }
  async function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault(); setSaving(true); setError(''); setMessage('');
    if (!personId && !category.trim()) { setError('Select a staff/person or enter a labour category.'); setSaving(false); return; }
    if (attendance === 'ABSENT' && Number(quantity) !== 0) { setError('Absent labour quantity must be zero.'); setSaving(false); return; }
    const body = { labourDate, projectId: projectId ? Number(projectId) : null, personId: personId ? Number(personId) : null, labourCategory: category, attendanceStatus: attendance, quantity: Number(quantity), unit, rate: Number(rate), paymentStatus, notes };
    try { await api<LabourRecord>(editingId ? `labour-records/${editingId}` : 'labour-records', editingId ? 'PUT' : 'POST', body); setMessage(editingId ? 'Labour record updated.' : 'Labour record saved.'); resetForm(); await loadRecords(); }
    catch (e) { setError((e as Error).message); } finally { setSaving(false); }
  }
  function exportRecords() {
    if (!result || result.items.length === 0) { setMessage('There are no labour records matching the current filters to export.'); return; }
    setExporting(true); setMessage('');
    const rows = [
      ['Labour date', 'Project', 'Staff/person', 'Labour category', 'Attendance', 'Quantity', 'Unit', 'Rate', 'Total amount', 'Payment status', 'Notes'],
      ...result.items.map(record => [record.labourDate, record.projectName, record.personName || '—', record.labourCategory || '—', attendanceLabel(record.attendanceStatus), record.quantity, record.unit === 'DAY' ? 'Day' : 'Hour', currency(record.rate), currency(record.totalAmount), paymentLabel(record.paymentStatus), record.notes || '—'])
    ];
    const fileName = filterFromDate && filterToDate ? csvFileName('labour-records', filterFromDate, filterToDate) : 'labour-records-filtered.csv';
    downloadCsv(fileName, rows); setMessage(`Labour records CSV exported as ${fileName}.`); setExporting(false);
  }

  return <>
    <section className="panel labour-records-panel"><div className="section-heading"><div><h2>{editingId ? 'Edit labour record' : 'Record labour cost'}</h2><p>Record attendance and labour cost without exposing sensitive staff identity documents.</p></div></div>
      <form onSubmit={save}><fieldset disabled={saving || readOnly}><div className="form-grid">
        <label>Labour date<input type="date" required value={labourDate} onChange={e => setLabourDate(e.target.value)} /></label>
        <label>Project<select required value={projectId} onChange={e => setProjectId(e.target.value)}><option value="">Select project</option>{m.projects.map(project => <option key={project.id} value={project.id}>{project.name}</option>)}</select></label>
        <label>Staff/person (optional)<select value={personId} onChange={e => setPersonId(e.target.value)}><option value="">Not selected</option>{m.persons.map(person => <option key={person.id} value={person.id}>{person.name}</option>)}</select></label>
        <label>Labour category (optional)<input maxLength={100} value={category} onChange={e => setCategory(e.target.value)} placeholder="Mason, helper, operator" /></label>
        <label>Attendance status<select value={attendance} onChange={e => { setAttendance(e.target.value); if (e.target.value === 'ABSENT') setQuantity('0'); }}>{[['PRESENT', 'Present'], ['HALF_DAY', 'Half day'], ['ABSENT', 'Absent']].map(([value, label]) => <option key={value} value={value}>{label}</option>)}</select></label>
        <label>Quantity<input type="number" min={attendance === 'ABSENT' ? '0' : '0.001'} step="0.001" required value={quantity} onChange={e => setQuantity(e.target.value)} /></label>
        <label>Unit<select value={unit} onChange={e => setUnit(e.target.value)}><option value="DAY">Day</option><option value="HOUR">Hour</option></select></label>
        <label>Rate<input type="number" min="0" step="0.01" required value={rate} onChange={e => setRate(e.target.value)} /></label>
        <label>Total amount (calculated)<input readOnly value={currency(calculatedTotal)} /></label>
        <label>Payment status<select value={paymentStatus} onChange={e => setPaymentStatus(e.target.value)}><option value="UNPAID">Unpaid</option><option value="PARTIALLY_PAID">Partially paid</option><option value="PAID">Paid</option></select></label>
      </div><label>Notes (optional)<textarea maxLength={2000} value={notes} onChange={e => setNotes(e.target.value)} /></label><div className="expense-form-actions"><button className="primary" disabled={saving || readOnly}>{saving ? 'Saving...' : editingId ? 'Update record' : 'Save labour record'}</button>{editingId && <button type="button" disabled={saving || readOnly} onClick={resetForm}>Cancel edit</button>}</div></fieldset></form>
      {error && <p className="notice error" role="alert">{error}</p>}{message && <p className="notice" role="status">{message}</p>}
    </section>
    <section className="panel labour-records-list-panel"><div className="section-heading"><div><h2>Labour records</h2><p>Filter saved labour attendance and cost records.</p></div><div className="smart-report-actions"><button type="button" onClick={() => void loadRecords()}>{loading ? 'Loading...' : 'Apply filters'}</button><button type="button" disabled={exporting} onClick={exportRecords}>{exporting ? 'Preparing...' : 'Export CSV'}</button></div></div>
      <div className="form-grid labour-filters"><label>From date<input type="date" value={filterFromDate} onChange={e => setFilterFromDate(e.target.value)} /></label><label>To date<input type="date" value={filterToDate} onChange={e => setFilterToDate(e.target.value)} /></label><label>Project<select value={filterProjectId} onChange={e => setFilterProjectId(e.target.value)}><option value="">All projects</option>{m.projects.map(project => <option key={project.id} value={project.id}>{project.name}</option>)}</select></label><label>Staff/person<select value={filterPersonId} onChange={e => setFilterPersonId(e.target.value)}><option value="">All staff</option>{m.persons.map(person => <option key={person.id} value={person.id}>{person.name}</option>)}</select></label><label>Category<input value={filterCategory} onChange={e => setFilterCategory(e.target.value)} placeholder="Search category" /></label><label>Payment status<select value={filterPaymentStatus} onChange={e => setFilterPaymentStatus(e.target.value)}><option value="">All statuses</option><option value="UNPAID">Unpaid</option><option value="PARTIALLY_PAID">Partially paid</option><option value="PAID">Paid</option></select></label></div>
      <p className="expense-total"><strong>Filtered labour total: {currency(result?.totalAmount || 0)} · Quantity: {(result?.totalQuantity || 0).toLocaleString(undefined, { maximumFractionDigits: 3 })}</strong></p>
      {result && result.items.length ? <div className={tableScrollClass(result.items.length)}><table className="expenses-table"><thead><tr><th>Date</th><th>Project</th><th>Person/category</th><th>Attendance</th><th>Quantity</th><th>Unit</th><th>Rate</th><th>Total amount</th><th>Payment status</th><th>Edit</th></tr></thead><tbody>{result.items.map(record => <tr key={record.id}><td>{record.labourDate}</td><td>{record.projectName}</td><td>{record.personName || '—'}{record.labourCategory && <small className="block">{record.labourCategory}</small>}</td><td>{attendanceLabel(record.attendanceStatus)}</td><td>{record.quantity}</td><td>{record.unit === 'DAY' ? 'Day' : 'Hour'}</td><td className="numeric">{currency(record.rate)}</td><td className="numeric">{currency(record.totalAmount)}</td><td>{paymentLabel(record.paymentStatus)}</td><td>{!readOnly && <button type="button" onClick={() => edit(record)}>Edit</button>}</td></tr>)}</tbody></table></div> : <p className="empty">{result ? 'No labour records found for these filters.' : 'Loading labour records...'}</p>}
    </section>
  </>;
}

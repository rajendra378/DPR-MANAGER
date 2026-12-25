import { useEffect, useRef, useState } from 'react';
import type { FormEvent } from 'react';
import {
  api,
  expenseReceiptUrl,
  reimbursementExpenseAttachmentUrl,
  reimbursementTransferAttachmentUrl,
  tableScrollClass,
  today,
  uploadTransferReimbursementAttachment
} from './operationsApi';
import type { Masters, ReimbursementLedger as ReimbursementLedgerResponse, ReimbursementLedgerEntry, ReimbursementTransfer } from './operationsApi';
import { csvFileName, downloadCsv } from './csvExport';

const currency = (value: number) => value.toLocaleString('en-IN', { style: 'currency', currency: 'INR', minimumFractionDigits: 2, maximumFractionDigits: 2 });
const attachmentSizeLimit = 10 * 1024 * 1024;
const attachmentTypes: Record<string, string> = {
  '.jpg': 'image/jpeg', '.jpeg': 'image/jpeg', '.png': 'image/png', '.webp': 'image/webp',
  '.pdf': 'application/pdf', '.doc': 'application/msword',
  '.docx': 'application/vnd.openxmlformats-officedocument.wordprocessingml.document'
};
const attachmentAccept = '.jpg,.jpeg,.png,.webp,.pdf,.doc,.docx,image/jpeg,image/png,image/webp,application/pdf,application/msword,application/vnd.openxmlformats-officedocument.wordprocessingml.document';
const paymentModes = [
  ['BANK_TRANSFER', 'Bank transfer'], ['NEFT', 'NEFT'], ['RTGS', 'RTGS'], ['UPI', 'UPI'], ['CASH', 'Cash'], ['OTHER', 'Other']
] as const;

function entryType(entry: ReimbursementLedgerEntry) {
  return entry.entryType === 'EMPLOYEE_SPENT' ? 'Employee Spent' : 'Company Transfer';
}
function attachmentType(contentType: string) {
  if (contentType === 'application/pdf') return 'PDF';
  if (contentType === 'application/msword') return 'DOC';
  if (contentType.includes('wordprocessingml')) return 'DOCX';
  return contentType.split('/').pop()?.toUpperCase() || 'FILE';
}
function statusClass(status: string) {
  return status === 'Company owes employee' ? 'ledger-status owes' : status === 'Advance available' ? 'ledger-status advance' : 'ledger-status equal';
}
function statusExplanation(status: string) {
  if (status === 'Company owes employee') return 'The company transferred less than the employee spent.';
  if (status === 'Advance available') return 'The company transferred more than the employee spent; the remaining amount is available for future expenses.';
  return 'No amount is pending. Company transfer exactly matches employee spending.';
}

export function ReimbursementLedger({ m, readOnly = false }: { m: Masters; readOnly?: boolean }) {
  const [employeeId, setEmployeeId] = useState(''), [projectId, setProjectId] = useState(''), [fromDate, setFromDate] = useState(''), [toDate, setToDate] = useState('');
  const [ledger, setLedger] = useState<ReimbursementLedgerResponse | null>(null), [loading, setLoading] = useState(false), [exporting, setExporting] = useState(false);
  const [showTransfer, setShowTransfer] = useState(false), [transferEmployeeId, setTransferEmployeeId] = useState(''), [transferProjectId, setTransferProjectId] = useState(''), [transferDate, setTransferDate] = useState(today), [transferAmount, setTransferAmount] = useState(''), [transferPaymentMode, setTransferPaymentMode] = useState(''), [transferDetails, setTransferDetails] = useState(''), [transferNotes, setTransferNotes] = useState('');
  const [transferAttachment, setTransferAttachment] = useState<File | null>(null), [transferAttachmentError, setTransferAttachmentError] = useState('');
  const [savingTransfer, setSavingTransfer] = useState(false), [error, setError] = useState(''), [message, setMessage] = useState('');
  const transferAttachmentRef = useRef<HTMLInputElement>(null);

  async function loadLedger() {
    setLoading(true); setError('');
    try {
      const query = new URLSearchParams();
      if (employeeId) query.set('personId', employeeId);
      if (projectId) query.set('projectId', projectId);
      if (fromDate) query.set('fromDate', fromDate);
      if (toDate) query.set('toDate', toDate);
      setLedger(await api<ReimbursementLedgerResponse>(`reimbursement-ledger?${query.toString()}`));
    } catch (e) { setError((e as Error).message); } finally { setLoading(false); }
  }
  useEffect(() => { void loadLedger(); }, []);

  function resetTransfer() {
    setTransferEmployeeId(''); setTransferProjectId(''); setTransferDate(today); setTransferAmount(''); setTransferPaymentMode(''); setTransferDetails(''); setTransferNotes(''); setTransferAttachment(null); setTransferAttachmentError(''); setShowTransfer(false);
    if (transferAttachmentRef.current) transferAttachmentRef.current.value = '';
  }
  function selectTransferAttachment(file: File | undefined) {
    setTransferAttachmentError('');
    if (!file) { setTransferAttachment(null); return; }
    const extension = file.name.slice(file.name.lastIndexOf('.')).toLowerCase();
    const expectedType = attachmentTypes[extension];
    if (!expectedType || (file.type && file.type !== expectedType)) {
      setTransferAttachment(null); if (transferAttachmentRef.current) transferAttachmentRef.current.value = '';
      setTransferAttachmentError('Only JPG, JPEG, PNG, WEBP, PDF, DOC and DOCX attachments are supported.'); return;
    }
    if (file.size > attachmentSizeLimit) {
      setTransferAttachment(null); if (transferAttachmentRef.current) transferAttachmentRef.current.value = '';
      setTransferAttachmentError('Transfer attachment must be 10 MB or smaller.'); return;
    }
    setTransferAttachment(file);
  }
  function removeTransferAttachment() {
    setTransferAttachment(null); setTransferAttachmentError('');
    if (transferAttachmentRef.current) transferAttachmentRef.current.value = '';
  }
  async function saveTransfer(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (transferAttachmentError) { setError(transferAttachmentError); return; }
    setSavingTransfer(true); setError(''); setMessage('');
    const body = { transferDate, personId: transferEmployeeId ? Number(transferEmployeeId) : null, projectId: transferProjectId ? Number(transferProjectId) : null, amount: Number(transferAmount), paymentMode: transferPaymentMode, transactionDetails: transferDetails, notes: transferNotes };
    try {
      const saved = await api<ReimbursementTransfer>('reimbursement-transfers', 'POST', body);
      if (transferAttachment) {
        try { await uploadTransferReimbursementAttachment(saved.id, transferAttachment); }
        catch (uploadError) {
          await loadLedger();
          setShowTransfer(true);
          setError(`Transfer saved, but attachment upload failed: ${(uploadError as Error).message}. Retry the attachment upload.`);
          setMessage('Company transfer saved. The attachment can be retried without losing the transfer.');
          return;
        }
      }
      setMessage('Company transfer saved.'); resetTransfer(); await loadLedger();
    } catch (e) { setError((e as Error).message); } finally { setSavingTransfer(false); }
  }
  function exportLedger() {
    if (!ledger || ledger.items.length === 0) { setMessage('There are no reimbursement entries matching the current filters to export.'); return; }
    setExporting(true); setMessage('');
    const rows = [
      ['Date', 'Employee', 'Project', 'Entry type', 'Description', 'Employee spent', 'Company transferred', 'Running balance', 'Payment mode', 'Transaction details', 'Status'],
      ...ledger.items.map(entry => [entry.date, entry.employeeName, entry.projectName || 'General', entryType(entry), entry.description, currency(entry.employeeSpent), currency(entry.companyTransfer), currency(entry.runningBalance), entry.paymentMode || '—', entry.transactionDetails || '—', entry.status])
    ];
    const fileName = fromDate && toDate ? csvFileName('employee-reimbursement-ledger', fromDate, toDate) : 'employee-reimbursement-ledger-filtered.csv';
    downloadCsv(fileName, rows); setMessage(`Reimbursement ledger CSV exported as ${fileName}.`); setExporting(false);
  }

  return <section className="panel reimbursement-ledger-panel">
    <div className="section-heading"><div><h2>Employee reimbursement ledger</h2><p>Compare linked employee-paid expenses with cumulative company transfers. Individual expenses are not marked as reimbursed.</p></div>{!readOnly && <button type="button" className="primary" onClick={() => { setShowTransfer(value => !value); setError(''); }}>{showTransfer ? 'Close transfer form' : 'Add Transfer'}</button>}</div>
    <div className="form-grid reimbursement-filters">
      <label>Employee<select value={employeeId} onChange={e => setEmployeeId(e.target.value)}><option value="">All employees</option>{m.persons.map(person => <option key={person.id} value={person.id}>{person.name}</option>)}</select></label>
      <label>Project<select value={projectId} onChange={e => setProjectId(e.target.value)}><option value="">All projects</option>{m.projects.map(project => <option key={project.id} value={project.id}>{project.name}</option>)}</select></label>
      <label>From date<input type="date" value={fromDate} onChange={e => setFromDate(e.target.value)} /></label>
      <label>To date<input type="date" value={toDate} onChange={e => setToDate(e.target.value)} /></label>
      <div className="filter-action"><button type="button" className="primary" disabled={loading} onClick={() => void loadLedger()}>{loading ? 'Loading...' : 'View Ledger'}</button></div>
    </div>
    {showTransfer && !readOnly && <form className="reimbursement-transfer-form" onSubmit={saveTransfer}><h3>Add company transfer</h3><div className="form-grid">
      <label>Employee<select required value={transferEmployeeId} onChange={e => setTransferEmployeeId(e.target.value)}><option value="">Select employee</option>{m.persons.map(person => <option key={person.id} value={person.id}>{person.name}</option>)}</select></label>
      <label>Project (optional)<select value={transferProjectId} onChange={e => setTransferProjectId(e.target.value)}><option value="">All-project / general transfer</option>{m.projects.map(project => <option key={project.id} value={project.id}>{project.name}</option>)}</select></label>
      <label>Transfer date<input type="date" required value={transferDate} onChange={e => setTransferDate(e.target.value)} /></label>
      <label>Amount transferred<input required type="number" min="0.01" step="0.01" value={transferAmount} onChange={e => setTransferAmount(e.target.value)} /></label>
      <label>Payment mode<select required value={transferPaymentMode} onChange={e => setTransferPaymentMode(e.target.value)}><option value="">Select payment mode</option>{paymentModes.map(([value, label]) => <option key={value} value={value}>{label}</option>)}</select></label>
      <label>Transaction details (optional)<input maxLength={500} value={transferDetails} onChange={e => setTransferDetails(e.target.value)} /></label>
      <label>Attachment (optional)<input ref={transferAttachmentRef} type="file" accept={attachmentAccept} onChange={e => selectTransferAttachment(e.target.files?.[0])} /></label>
    </div><label>Notes (optional)<textarea maxLength={2000} value={transferNotes} onChange={e => setTransferNotes(e.target.value)} /></label>
      {transferAttachment && <p className="file-selection">Selected transfer attachment: <strong>{transferAttachment.name}</strong> <button type="button" onClick={removeTransferAttachment} disabled={savingTransfer}>Remove</button></p>}
      {transferAttachmentError && <p className="notice error" role="alert">{transferAttachmentError}</p>}
      <div className="expense-form-actions"><button type="submit" className="primary" disabled={savingTransfer}>{savingTransfer ? 'Saving...' : 'Save transfer'}</button><button type="button" disabled={savingTransfer} onClick={resetTransfer}>Cancel</button></div>
    </form>}
    {error && <p className="notice error" role="alert">{error}</p>}{message && <p className="notice" role="status">{message}</p>}
    {ledger && <>
      <div className="reimbursement-summary-grid">
        <div className="reimbursement-summary-card spent"><span>Employee Spent</span><strong>{currency(ledger.employeeSpent)}</strong><small>Linked employee-paid expenses</small></div>
        <div className="reimbursement-summary-card transferred"><span>Company Transferred</span><strong>{currency(ledger.companyTransferred)}</strong><small>Cumulative company transfers</small></div>
        <div className="reimbursement-summary-card balance"><span>Balance / Advance</span><strong>{currency(ledger.balance)}</strong><small>{ledger.balance < 0 ? `${currency(Math.abs(ledger.balance))} due` : ledger.balance > 0 ? 'Available for future expenses' : 'Settled'}</small></div>
        <div className={`reimbursement-summary-card ${statusClass(ledger.status)}`}><span>Status</span><strong>{ledger.status}</strong><small>Settlement status</small></div>
      </div>
      <div className="reimbursement-ledger-layout">
        <div className="reimbursement-table-section"><div className="section-heading"><div><h3>Reimbursement ledger</h3><p>Running balance = previous balance + company transfer − employee spent.</p></div><button type="button" disabled={exporting} onClick={exportLedger}>{exporting ? 'Preparing...' : 'Export CSV'}</button></div>
          {ledger.items.length ? <div className={tableScrollClass(ledger.items.length)}><table className="reimbursement-ledger-table"><thead><tr><th>Date</th><th>Employee</th><th>Project</th><th>Entry type</th><th>Description</th><th>Employee spent</th><th>Company transfer</th><th>Running balance</th><th>Payment mode</th><th>Transaction details</th><th>Status</th><th>Attachment</th><th>View</th></tr></thead><tbody>{ledger.items.map(entry => <tr key={`${entry.entryType}-${entry.expenseId || entry.transferId}`}><td>{entry.date}</td><td>{entry.employeeName}</td><td>{entry.projectName || 'General'}</td><td>{entryType(entry)}</td><td className="preserve-text">{entry.description}</td><td className="numeric">{entry.employeeSpent ? currency(entry.employeeSpent) : '—'}</td><td className="numeric">{entry.companyTransfer ? currency(entry.companyTransfer) : '—'}</td><td className="numeric">{currency(entry.runningBalance)}</td><td>{entry.paymentMode || '—'}</td><td className="preserve-text">{entry.transactionDetails || '—'}</td><td><span className={statusClass(entry.status)}>{entry.status}</span></td><td>{entry.attachment ? <span className="attachment-type">{attachmentType(entry.attachment.contentType)}</span> : entry.receipt ? <span className="attachment-type">{attachmentType(entry.receipt.contentType)} receipt</span> : '—'}</td><td>{entry.attachment && (entry.expenseId || entry.transferId) && <a href={entry.expenseId ? reimbursementExpenseAttachmentUrl(entry.expenseId) : reimbursementTransferAttachmentUrl(entry.transferId!)} target="_blank" rel="noreferrer">Attachment</a>}{entry.attachment && entry.receipt && ' · '}{entry.receipt && entry.expenseId && <a href={expenseReceiptUrl(entry.expenseId)} target="_blank" rel="noreferrer">Receipt</a>}{!entry.attachment && !entry.receipt && '—'}</td></tr>)}</tbody><tfoot><tr><th colSpan={5}>Total</th><th className="numeric">{currency(ledger.employeeSpent)}</th><th className="numeric">{currency(ledger.companyTransferred)}</th><th className="numeric">{currency(ledger.balance)}</th><th colSpan={5}></th></tr></tfoot></table></div> : <p className="empty">No linked employee expenses or company transfers match these filters.</p>}
        </div>
        <aside className="reimbursement-settlement"><h3>Settlement Summary</h3><p className="settlement-equation">{currency(ledger.companyTransferred)} − {currency(ledger.employeeSpent)} = <strong>{currency(ledger.balance)}</strong></p><dl><div><dt>Company Transferred</dt><dd>{currency(ledger.companyTransferred)}</dd></div><div><dt>Employee Spent</dt><dd>{currency(ledger.employeeSpent)}</dd></div><div><dt>Balance / Advance</dt><dd>{currency(ledger.balance)}</dd></div><div><dt>Settlement Status</dt><dd><span className={statusClass(ledger.status)}>{ledger.status}</span></dd></div></dl><p>{statusExplanation(ledger.status)}</p></aside>
      </div>
    </>}
  </section>;
}

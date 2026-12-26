import { useEffect, useState } from 'react';
import type { KeyboardEvent } from 'react';
import { expenseReceiptUrl, partySpendingLedger, reimbursementPartyAttachmentUrl, reimbursementPartySuggestions, tableScrollClass } from './operationsApi';
import type { Masters, PartySpendingLedger, ReimbursementPartySuggestion } from './operationsApi';
import { csvFileName, downloadCsv } from './csvExport';

const currency = (value: number) => value.toLocaleString('en-IN', { style: 'currency', currency: 'INR', minimumFractionDigits: 2, maximumFractionDigits: 2 });
const partyTypeLabel = (type: ReimbursementPartySuggestion['partyType']) => type === 'EMPLOYEE' ? 'Employee' : type === 'VENDOR_PAYEE' ? 'Vendor/Payee' : 'Dynamic Name';
const attachmentType = (contentType: string) => contentType === 'application/pdf' ? 'PDF' : contentType.includes('wordprocessingml') ? 'DOCX' : contentType === 'application/msword' ? 'DOC' : contentType.split('/').pop()?.toUpperCase() || 'FILE';

export function ReimbursementLedger({ m }: { m: Masters; readOnly?: boolean }) {
  const [partyId, setPartyId] = useState(''), [partyQuery, setPartyQuery] = useState(''), [partySuggestions, setPartySuggestions] = useState<ReimbursementPartySuggestion[]>([]), [partyOpen, setPartyOpen] = useState(false), [partyActiveIndex, setPartyActiveIndex] = useState(-1);
  const [projectId, setProjectId] = useState(''), [fromDate, setFromDate] = useState(''), [toDate, setToDate] = useState(''), [ledger, setLedger] = useState<PartySpendingLedger | null>(null), [loading, setLoading] = useState(false), [exporting, setExporting] = useState(false), [error, setError] = useState(''), [message, setMessage] = useState('');

  useEffect(() => {
    let cancelled = false; const timer = window.setTimeout(async () => { try { const result = await reimbursementPartySuggestions(partyQuery); if (!cancelled) { setPartySuggestions(result); setPartyActiveIndex(-1); } } catch { if (!cancelled) setPartySuggestions([]); } }, 180);
    return () => { cancelled = true; window.clearTimeout(timer); };
  }, [partyQuery]);
  useEffect(() => { if (!partyId) return; void loadLedger(); }, []);

  async function loadLedger() {
    if (!partyId) { setLedger(null); setMessage('Select a Party to view its spending ledger.'); return; }
    setLoading(true); setError('');
    try { setLedger(await partySpendingLedger(Number(partyId), fromDate, toDate, projectId)); setMessage(''); } catch (e) { setError((e as Error).message); } finally { setLoading(false); }
  }
  function chooseParty(party: ReimbursementPartySuggestion) { setPartyId(String(party.id)); setPartyQuery(party.displayName); setPartyOpen(false); setPartyActiveIndex(-1); }
  function onPartyKeyDown(event: KeyboardEvent<HTMLInputElement>) {
    if (event.key === 'ArrowDown') { event.preventDefault(); setPartyOpen(true); setPartyActiveIndex(index => Math.min(index + 1, partySuggestions.length - 1)); }
    else if (event.key === 'ArrowUp') { event.preventDefault(); setPartyActiveIndex(index => Math.max(index - 1, 0)); }
    else if (event.key === 'Enter' && partyActiveIndex >= 0 && partySuggestions[partyActiveIndex]) { event.preventDefault(); chooseParty(partySuggestions[partyActiveIndex]); }
    else if (event.key === 'Escape') setPartyOpen(false);
  }
  function exportLedger() {
    if (!ledger || ledger.items.length === 0) { setMessage('There are no spending entries matching the current filters to export.'); return; }
    setExporting(true); const rows = [['Date', 'Party', 'Party type', 'Project', 'Description', 'Expense amount', 'Payment method', 'Receipt reference'], ...ledger.items.map(entry => [entry.date, entry.partyName, partyTypeLabel(entry.partyType), entry.projectName || 'General', entry.description, currency(entry.amount), entry.paymentMode || '—', entry.receiptReference || '—'])];
    const fileName = fromDate && toDate ? csvFileName('party-spending-ledger', fromDate, toDate) : 'party-spending-ledger-filtered.csv'; downloadCsv(fileName, rows); setMessage(`Ledger CSV exported as ${fileName}.`); setExporting(false);
  }

  return <section className="panel reimbursement-ledger-panel"><div className="section-heading"><div><h2>Employee / Vendor / Payee Ledger</h2><p>View spending entries for a reusable party identity. Company transfers and advances are handled separately.</p></div></div>
    <div className="form-grid reimbursement-filters"><label>Party<div className="party-combobox"><input value={partyQuery} role="combobox" aria-autocomplete="list" aria-expanded={partyOpen} aria-controls="ledger-party-suggestions" onFocus={() => setPartyOpen(true)} onKeyDown={onPartyKeyDown} onChange={e => { setPartyQuery(e.target.value); setPartyId(''); setPartyOpen(true); }} placeholder="Search employee, vendor or payee" />{partyOpen && <div id="ledger-party-suggestions" className="party-suggestions" role="listbox">{partySuggestions.length ? partySuggestions.map((party, index) => <button type="button" role="option" aria-selected={index === partyActiveIndex} className={index === partyActiveIndex ? 'active' : ''} key={party.id} onMouseDown={e => e.preventDefault()} onClick={() => chooseParty(party)}><span>{party.displayName}</span><small>{partyTypeLabel(party.partyType)}</small></button>) : <p>{partyQuery.trim() ? 'No matching name.' : 'Search employees and Vendor/Payee names.'}</p>}</div>}</div></label><label>Project<select value={projectId} onChange={e => setProjectId(e.target.value)}><option value="">All projects</option>{m.projects.map(project => <option key={project.id} value={project.id}>{project.name}</option>)}</select></label><label>From date<input type="date" value={fromDate} onChange={e => setFromDate(e.target.value)} /></label><label>To date<input type="date" value={toDate} onChange={e => setToDate(e.target.value)} /></label><div className="filter-action"><button type="button" className="primary" disabled={loading} onClick={() => void loadLedger()}>{loading ? 'Loading...' : 'View Ledger'}</button></div></div>
    {error && <p className="notice error" role="alert">{error}</p>}{message && <p className="notice" role="status">{message}</p>}
    {ledger && <><div className="party-ledger-total"><strong>{ledger.partyName} — {partyTypeLabel(ledger.partyType || 'DYNAMIC_NAME')}</strong><span>Total spending: {currency(ledger.totalSpent)}</span></div><div className="section-heading"><div><h3>Spending ledger</h3><p>Only expense entries are shown. Existing receipt uploads remain available.</p></div><button type="button" disabled={exporting} onClick={exportLedger}>{exporting ? 'Preparing...' : 'Export CSV'}</button></div>{ledger.items.length ? <div className={tableScrollClass(ledger.items.length)}><table className="party-ledger-table"><thead><tr><th>Date</th><th>Party</th><th>Party type</th><th>Project</th><th>Description</th><th>Expense amount</th><th>Payment method</th><th>Receipt reference</th><th>Receipt attachment</th><th>View</th></tr></thead><tbody>{ledger.items.map(entry => <tr key={entry.expenseId}><td>{entry.date}</td><td>{entry.partyName}</td><td>{partyTypeLabel(entry.partyType)}</td><td>{entry.projectName || 'General'}</td><td className="preserve-text">{entry.description}</td><td className="numeric">{currency(entry.amount)}</td><td>{entry.paymentMode || '—'}</td><td>{entry.receiptReference || '—'}</td><td>{entry.attachment ? <span className="attachment-type">{attachmentType(entry.attachment.contentType)}</span> : entry.receipt ? <span className="attachment-type">{attachmentType(entry.receipt.contentType)}</span> : '—'}</td><td>{entry.attachment && entry.expenseId && <a href={reimbursementPartyAttachmentUrl(entry.expenseId)} target="_blank" rel="noreferrer">Attachment</a>}{entry.attachment && entry.receipt && ' · '}{entry.receipt && entry.expenseId && <a href={expenseReceiptUrl(entry.expenseId)} target="_blank" rel="noreferrer">Receipt</a>}{!entry.attachment && !entry.receipt && '—'}</td></tr>)}</tbody><tfoot><tr><th colSpan={5}>Total spending</th><th className="numeric">{currency(ledger.totalSpent)}</th><th colSpan={4}></th></tr></tfoot></table></div> : <p className="empty">No spending entries match these filters.</p>}</>}
  </section>;
}

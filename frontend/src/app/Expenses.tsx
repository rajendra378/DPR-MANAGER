import { useEffect, useRef, useState } from 'react';
import type { FormEvent } from 'react';
import { api, expenseReceiptUrl, today, tableScrollClass, uploadExpenseReceipt } from './operationsApi';
import type { ExpenseReceipt, Lookup, Masters } from './operationsApi';
import { csvFileName, downloadCsv } from './csvExport';

type Expense = {
  id: number;
  expenseDate: string;
  projectId: number | null;
  projectName: string | null;
  category: string;
  description: string;
  amount: number;
  vendorOrPayee: string | null;
  paymentMethod: string | null;
  receiptReference: string | null;
  notes: string | null;
  createdAt: string;
  receipt: ExpenseReceipt | null;
};
type ExpenseList = { items: Expense[]; totalAmount: number };
const currency = (value: number) => value.toLocaleString('en-IN', { style: 'currency', currency: 'INR', minimumFractionDigits: 2, maximumFractionDigits: 2 });
const receiptSizeLimit = 10 * 1024 * 1024;
const receiptTypes: Record<string, string> = { '.jpg': 'image/jpeg', '.jpeg': 'image/jpeg', '.png': 'image/png', '.webp': 'image/webp', '.gif': 'image/gif', '.pdf': 'application/pdf' };
const receiptAccept = '.jpg,.jpeg,.png,.webp,.gif,.pdf,image/jpeg,image/png,image/webp,image/gif,application/pdf';

export function Expenses({ m, readOnly = false }: { m: Masters; readOnly?: boolean }) {
  const [expenseDate, setExpenseDate] = useState(today), [projectId, setProjectId] = useState(''), [category, setCategory] = useState(''), [description, setDescription] = useState(''), [amount, setAmount] = useState('');
  const [vendorOrPayee, setVendorOrPayee] = useState(''), [paymentMethod, setPaymentMethod] = useState(''), [receiptReference, setReceiptReference] = useState(''), [notes, setNotes] = useState('');
  const [filterFromDate, setFilterFromDate] = useState(''), [filterToDate, setFilterToDate] = useState(''), [filterProjectId, setFilterProjectId] = useState(''), [filterCategory, setFilterCategory] = useState(''), [filterVendorOrPayee, setFilterVendorOrPayee] = useState('');
  const [result, setResult] = useState<ExpenseList | null>(null), [editingId, setEditingId] = useState<number | null>(null), [currentReceipt, setCurrentReceipt] = useState<ExpenseReceipt | null>(null);
  const [receiptFile, setReceiptFile] = useState<File | null>(null), [receiptFileError, setReceiptFileError] = useState('');
  const receiptInputRef = useRef<HTMLInputElement>(null);
  const [loading, setLoading] = useState(false), [saving, setSaving] = useState(false), [exporting, setExporting] = useState(false), [error, setError] = useState(''), [message, setMessage] = useState('');

  async function loadExpenses() {
    setLoading(true); setError('');
    try {
      const query = new URLSearchParams();
      if (filterFromDate) query.set('fromDate', filterFromDate);
      if (filterToDate) query.set('toDate', filterToDate);
      if (filterProjectId) query.set('projectId', filterProjectId);
      if (filterCategory.trim()) query.set('category', filterCategory.trim());
      if (filterVendorOrPayee.trim()) query.set('vendorOrPayee', filterVendorOrPayee.trim());
      setResult(await api<ExpenseList>(`expenses?${query.toString()}`));
    } catch (e) { setError((e as Error).message); } finally { setLoading(false); }
  }
  useEffect(() => { void loadExpenses(); }, []);

  function resetForm() {
    setExpenseDate(today); setProjectId(''); setCategory(''); setDescription(''); setAmount(''); setVendorOrPayee(''); setPaymentMethod(''); setReceiptReference(''); setNotes(''); setEditingId(null); setCurrentReceipt(null); setReceiptFile(null); setReceiptFileError('');
    if (receiptInputRef.current) receiptInputRef.current.value = '';
  }
  function edit(expense: Expense) {
    setEditingId(expense.id); setCurrentReceipt(expense.receipt); setReceiptFile(null); setReceiptFileError(''); if (receiptInputRef.current) receiptInputRef.current.value = '';
    setExpenseDate(expense.expenseDate); setProjectId(expense.projectId ? String(expense.projectId) : ''); setCategory(expense.category); setDescription(expense.description); setAmount(String(expense.amount)); setVendorOrPayee(expense.vendorOrPayee || ''); setPaymentMethod(expense.paymentMethod || ''); setReceiptReference(expense.receiptReference || ''); setNotes(expense.notes || ''); setMessage(''); setError('');
    window.scrollTo({ top: 0, behavior: 'smooth' });
  }
  function selectReceipt(file: File | undefined) {
    setReceiptFileError('');
    if (!file) { setReceiptFile(null); return; }
    const extension = file.name.slice(file.name.lastIndexOf('.')).toLowerCase();
    const expectedType = receiptTypes[extension];
    if (!expectedType || (file.type && file.type !== expectedType)) {
      setReceiptFile(null); if (receiptInputRef.current) receiptInputRef.current.value = '';
      setReceiptFileError('Only JPG, JPEG, PNG, WEBP, GIF and PDF receipt files are supported.'); return;
    }
    if (file.size > receiptSizeLimit) {
      setReceiptFile(null); if (receiptInputRef.current) receiptInputRef.current.value = '';
      setReceiptFileError('Receipt file must be 10 MB or smaller.'); return;
    }
    setReceiptFile(file);
  }
  function removeSelectedReceipt() {
    setReceiptFile(null); setReceiptFileError('');
    if (receiptInputRef.current) receiptInputRef.current.value = '';
  }
  async function saveExpense(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (receiptFileError) { setError(receiptFileError); return; }
    setSaving(true); setError(''); setMessage('');
    const body = { expenseDate, projectId: projectId ? Number(projectId) : null, category, description, amount: Number(amount), vendorOrPayee, paymentMethod, receiptReference, notes };
    try {
      const wasEditing = editingId !== null;
      const saved = await api<Expense>(editingId ? `expenses/${editingId}` : 'expenses', editingId ? 'PUT' : 'POST', body);
      if (receiptFile) {
        try { await uploadExpenseReceipt(saved.id, receiptFile); }
        catch (uploadError) {
          await loadExpenses();
          setEditingId(saved.id);
          setError(`Expense saved, but receipt upload failed: ${(uploadError as Error).message}. Retry the receipt upload.`);
          setMessage('Expense saved. The receipt can be retried without losing the expense.');
          return;
        }
      }
      setMessage(wasEditing ? 'Expense updated.' : 'Expense saved.'); resetForm(); await loadExpenses();
    } catch (e) { setError((e as Error).message); } finally { setSaving(false); }
  }
  function exportExpenses() {
    if (!result || result.items.length === 0) { setMessage('There are no expenses matching the current filters to export.'); return; }
    setExporting(true); setMessage('');
    const rows = [
      ['Expense date', 'Project', 'Category', 'Description', 'Amount', 'Vendor/payee', 'Payment method', 'Voucher number', 'Notes'],
      ...result.items.map(expense => [expense.expenseDate, expense.projectName || 'General', expense.category, expense.description, currency(expense.amount), expense.vendorOrPayee || '—', expense.paymentMethod || '—', expense.receiptReference || '—', expense.notes || '—'])
    ];
    const fileName = filterFromDate && filterToDate ? csvFileName('expenses', filterFromDate, filterToDate) : 'expenses-filtered.csv';
    downloadCsv(fileName, rows);
    setMessage(`Expenses CSV exported as ${fileName}.`); setExporting(false);
  }

  return <>
    <section className="panel expenses-panel"><div className="section-heading"><div><h2>{editingId ? 'Edit expense' : 'Record an expense'}</h2><p>Track project or general expenses. Deletion is not enabled because this application has no authorization workflow for safe deletes.</p></div></div>
      <form onSubmit={saveExpense}><fieldset disabled={saving || readOnly}><div className="form-grid expense-form-grid">
        <label>Expense date<input type="date" required value={expenseDate} onChange={e => setExpenseDate(e.target.value)} /></label>
        <label>Project (optional)<select value={projectId} onChange={e => setProjectId(e.target.value)}><option value="">General expense</option>{m.projects.map(project => <option key={project.id} value={project.id}>{project.name}</option>)}</select></label>
        <label>Category<input required maxLength={100} value={category} onChange={e => setCategory(e.target.value)} placeholder="Fuel, travel, materials" /></label>
        <label>Amount (₹)<input required type="number" min="0.01" step="0.01" value={amount} onChange={e => setAmount(e.target.value)} /></label>
        <label>Description<input required maxLength={500} value={description} onChange={e => setDescription(e.target.value)} /></label>
        <label>Vendor / payee<input maxLength={200} value={vendorOrPayee} onChange={e => setVendorOrPayee(e.target.value)} /></label>
        <label>Payment method<input maxLength={50} value={paymentMethod} onChange={e => setPaymentMethod(e.target.value)} placeholder="Cash, UPI, bank" /></label>
        <label>Voucher number<input maxLength={100} value={receiptReference} onChange={e => setReceiptReference(e.target.value)} /></label>
        <label>Upload receipt image or PDF (optional)<input ref={receiptInputRef} type="file" accept={receiptAccept} onChange={e => selectReceipt(e.target.files?.[0])} /></label>
      </div>
      {receiptFile && <p className="file-selection">Selected receipt: <strong>{receiptFile.name}</strong> <button type="button" onClick={removeSelectedReceipt} disabled={saving || readOnly}>Remove</button></p>}
      {editingId && <p className="file-selection">Current receipt: {currentReceipt ? <a href={expenseReceiptUrl(editingId)} target="_blank" rel="noreferrer">{currentReceipt.fileName}</a> : 'No receipt uploaded.'}</p>}
      {receiptFileError && <p className="notice error" role="alert">{receiptFileError}</p>}
      <label>Notes<textarea maxLength={2000} value={notes} onChange={e => setNotes(e.target.value)} /></label>
      <div className="expense-form-actions"><button className="primary" disabled={saving || readOnly}>{saving ? 'Saving...' : editingId ? 'Update expense' : 'Save expense'}</button>{editingId && <button type="button" disabled={saving || readOnly} onClick={resetForm}>Cancel edit</button>}</div></fieldset></form>
      {error && <p className="notice error" role="alert">{error}</p>}{message && <p className="notice" role="status">{message}</p>}
    </section>
    <section className="panel expenses-list-panel"><div className="section-heading"><div><h2>Expenses</h2><p>Filter saved expenses by date, project, category or vendor/payee.</p></div><div className="smart-report-actions"><button type="button" onClick={() => void loadExpenses()}>{loading ? 'Loading...' : 'Apply filters'}</button><button type="button" disabled={exporting} onClick={exportExpenses}>{exporting ? 'Preparing...' : 'Export CSV'}</button></div></div>
      <div className="form-grid expense-filters"><label>From date<input type="date" value={filterFromDate} onChange={e => setFilterFromDate(e.target.value)} /></label><label>To date<input type="date" value={filterToDate} onChange={e => setFilterToDate(e.target.value)} /></label><label>Project<select value={filterProjectId} onChange={e => setFilterProjectId(e.target.value)}><option value="">All projects</option>{m.projects.map(project => <option key={project.id} value={project.id}>{project.name}</option>)}</select></label><label>Category<input value={filterCategory} onChange={e => setFilterCategory(e.target.value)} placeholder="Search category" /></label><label>Vendor / payee<input value={filterVendorOrPayee} onChange={e => setFilterVendorOrPayee(e.target.value)} placeholder="Search vendor or payee" /></label></div>
      <p className="expense-total"><strong>Total filtered expense: {currency(result?.totalAmount || 0)}</strong></p>
      {result && result.items.some(expense => expense.receipt) && <div className="receipt-links" aria-label="Uploaded expense receipts"><strong>Uploaded receipts</strong>{result.items.filter(expense => expense.receipt).map(expense => <a key={expense.id} href={expenseReceiptUrl(expense.id)} target="_blank" rel="noreferrer">View receipt: {expense.receipt!.fileName}</a>)}</div>}
      {result && result.items.length ? <div className={tableScrollClass(result.items.length)}><table className="expenses-table"><thead><tr><th>Date</th><th>Project</th><th>Category</th><th>Description</th><th>Amount</th><th>Vendor / payee</th><th>Payment</th><th>Voucher number</th><th>Receipt file</th>{!readOnly && <th>Edit</th>}</tr></thead><tbody>{result.items.map(expense => <tr key={expense.id}><td>{expense.expenseDate}</td><td>{expense.projectName || 'General'}</td><td>{expense.category}</td><td className="preserve-text">{expense.description}{expense.notes && <small className="block">{expense.notes}</small>}</td><td className="numeric">{currency(expense.amount)}</td><td>{expense.vendorOrPayee || '—'}</td><td>{expense.paymentMethod || '—'}</td><td>{expense.receiptReference || '—'}</td><td>{expense.receipt ? <a href={expenseReceiptUrl(expense.id)} target="_blank" rel="noreferrer">View receipt</a> : 'No receipt'}</td>{!readOnly && <td><button type="button" onClick={() => edit(expense)}>Edit</button></td>}</tr>)}</tbody></table></div> : <p className="empty">{result ? 'No expenses found for these filters.' : 'Loading expenses...'}</p>}
    </section>
  </>;
}

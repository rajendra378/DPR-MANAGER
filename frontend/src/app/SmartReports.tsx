import { useState } from 'react';
import type { FormEvent } from 'react';
import { api, today, tableScrollClass } from './operationsApi';
import type { Masters } from './operationsApi';
import { csvFileName, downloadCsv } from './csvExport';

type ReportColumn = { key: string; label: string };
type ReportResponse = {
  reportType: string;
  title: string;
  summary: string;
  columns: ReportColumn[];
  rows: Array<Record<string, unknown>>;
  fromDate: string;
  toDate: string;
};

const monthStart = () => {
  const date = new Date();
  return `${date.getFullYear()}-${String(date.getMonth() + 1).padStart(2, '0')}-01`;
};

function displayValue(value: unknown, key: string) {
  if (value === null || value === undefined || value === '') return '—';
  if (typeof value === 'number') {
    const formatted = value.toLocaleString(undefined, { maximumFractionDigits: 3 });
    return key === 'estimatedCost' ? `₹${formatted}` : formatted;
  }
  return String(value);
}

function reportCsvRows(report: ReportResponse) {
  return [
    ['Report title', report.title],
    ['Date range', `${report.fromDate} to ${report.toDate}`],
    ['Summary', report.summary],
    [],
    report.columns.map(column => column.label),
    ...report.rows.map(row => report.columns.map(column => displayValue(row[column.key], column.key)))
  ];
}

export function SmartReports({ m }: { m: Masters }) {
  const [prompt, setPrompt] = useState('');
  const [fromDate, setFromDate] = useState(monthStart);
  const [toDate, setToDate] = useState(today);
  const [dieselRate, setDieselRate] = useState('');
  const [projectId, setProjectId] = useState(''), [personId, setPersonId] = useState(''), [category, setCategory] = useState(''), [paymentStatus, setPaymentStatus] = useState('');
  const [report, setReport] = useState<ReportResponse | null>(null), [exportMessage, setExportMessage] = useState('');
  const [loading, setLoading] = useState(false), [error, setError] = useState('');

  async function generate(event: FormEvent<HTMLFormElement>) {
    event.preventDefault(); setLoading(true); setError(''); setReport(null); setExportMessage('');
    try {
      const rate = dieselRate.trim() ? Number(dieselRate) : null;
      if (rate !== null && !Number.isFinite(rate)) throw new Error('Diesel rate must be a valid number.');
      setReport(await api<ReportResponse>('reports/generate', 'POST', { prompt: prompt.trim(), fromDate, toDate, dieselRate: rate, projectId: projectId ? Number(projectId) : null, personId: personId ? Number(personId) : null, category: category.trim() || null, paymentStatus: paymentStatus || null }));
    } catch (e) { setError((e as Error).message); } finally { setLoading(false); }
  }

  function exportCsv() {
    if (!report || report.rows.length === 0) { setExportMessage('There are no report rows to export.'); return; }
    const fileName = csvFileName(report.title || report.reportType, report.fromDate, report.toDate);
    downloadCsv(fileName, reportCsvRows(report));
    setExportMessage(`CSV exported as ${fileName}.`);
  }

  const examples = [
    ['Diesel by vehicle', 'Show diesel consumed by each vehicle'],
    ['Diesel efficiency', 'Show diesel efficiency by vehicle'],
    ['Work summary', 'Show working hours and trips by vehicle'],
    ['Project summary', 'Give me a project DPR summary'],
    ['Maintenance cost', 'Show vehicle maintenance expenses'],
    ['Active rentals', 'Show active rented vehicles'],
    ['Rental usage', 'Show rental usage by vehicle'],
    ['Maintenance history', 'Show maintenance history']
  ];

  return <>
    <section className="panel smart-reports-panel">
      <div className="section-heading"><div><h2>Ask for a report</h2><p>Use one of the approved report questions. Results are read-only and calculated from saved records.</p></div></div>
      <form onSubmit={generate}>
        <label>Question<textarea required maxLength={500} value={prompt} onChange={e => setPrompt(e.target.value)} placeholder="Show diesel consumed by each vehicle this month" /></label>
        <div className="smart-report-examples"><span>Examples:</span>{examples.map(([label, value]) => <button key={label} type="button" onClick={() => setPrompt(value)}>{label}</button>)}</div>
        <div className="form-grid smart-report-filters">
          <label>From date<input type="date" required value={fromDate} onChange={e => setFromDate(e.target.value)} /></label>
          <label>To date<input type="date" required value={toDate} onChange={e => setToDate(e.target.value)} /></label>
          <label>Diesel rate (₹/litre, optional)<input type="number" min="0" step="0.01" value={dieselRate} onChange={e => setDieselRate(e.target.value)} placeholder="92" /></label>
          <label>Project filter<select value={projectId} onChange={e => setProjectId(e.target.value)}><option value="">All projects</option>{m.projects.map(project => <option key={project.id} value={project.id}>{project.name}</option>)}</select></label>
          <label>Staff/person filter<select value={personId} onChange={e => setPersonId(e.target.value)}><option value="">All staff</option>{m.persons.map(person => <option key={person.id} value={person.id}>{person.name}</option>)}</select></label>
          <label>Labour/expense category<input value={category} onChange={e => setCategory(e.target.value)} placeholder="Optional category" /></label>
          <label>Payment status<select value={paymentStatus} onChange={e => setPaymentStatus(e.target.value)}><option value="">All statuses</option><option value="UNPAID">Unpaid</option><option value="PARTIALLY_PAID">Partially paid</option><option value="PAID">Paid</option></select></label>
          <div className="filter-action"><button className="primary" disabled={loading}>{loading ? 'Generating...' : 'Generate report'}</button></div>
        </div>
      </form>
      {error && <p className="notice error" role="alert">{error}</p>}
    </section>
    {report && <section className="panel smart-report-result" aria-live="polite">
      <div className="section-heading"><div><h2>{report.title}</h2><p>{report.summary}</p><small>{report.fromDate} to {report.toDate}</small></div><div className="smart-report-actions"><button type="button" onClick={() => window.print()}>Print / Save PDF</button><button type="button" onClick={exportCsv}>Export CSV</button></div></div>
      {exportMessage && <p className={`notice ${report.rows.length ? 'success' : 'warning'}`} role="status">{exportMessage}</p>}
      {report.rows.length ? <div className={tableScrollClass(report.rows.length)}><table><thead><tr>{report.columns.map(column => <th key={column.key}>{column.label}</th>)}</tr></thead><tbody>{report.rows.map((row, index) => <tr key={index}>{report.columns.map(column => <td key={column.key}>{displayValue(row[column.key], column.key)}</td>)}</tr>)}</tbody></table></div> : <p className="empty">No records found for this report and date range.</p>}
    </section>}
  </>;
}

import { useCallback, useEffect, useState } from 'react';
import { api, litres } from './operationsApi';
import type { DashboardSummary as DashboardSummaryData } from './operationsApi';

const currency = (value: number) => value.toLocaleString('en-IN', { style: 'currency', currency: 'INR', minimumFractionDigits: 2, maximumFractionDigits: 2 });

type Card = { label: string; value: string; note: string; accent: string };

export function DashboardSummary() {
  const [summary, setSummary] = useState<DashboardSummaryData | null>(null), [loading, setLoading] = useState(true), [error, setError] = useState('');
  const load = useCallback(async () => {
    setLoading(true); setError('');
    try { setSummary(await api<DashboardSummaryData>('dashboard/summary')); }
    catch (e) { setError((e as Error).message); }
    finally { setLoading(false); }
  }, []);
  useEffect(() => { void load(); }, [load]);

  const cards: Card[] = summary ? [
    { label: "Today's DPRs", value: summary.todayDprCount.toLocaleString(), note: `As of ${summary.asOfDate}`, accent: 'blue' },
    { label: 'Active vehicles', value: summary.activeVehicleCount.toLocaleString(), note: 'Registered and active', accent: 'cyan' },
    { label: 'Diesel used today', value: `${litres(summary.dieselUsedTodayLitres)} L`, note: `As of ${summary.asOfDate}`, accent: 'amber' },
    { label: "This month's expenses", value: currency(summary.monthExpenseTotal), note: `Since ${summary.monthStart}`, accent: 'green' },
    { label: 'Active rental / usage', value: summary.activeRentalUsageCount.toLocaleString(), note: 'Open rental periods', accent: 'violet' },
    { label: 'Maintenance this month', value: summary.maintenanceRecordsThisMonth.toLocaleString(), note: `Since ${summary.monthStart}`, accent: 'rose' }
  ] : [];
  const noActivity = summary && summary.todayDprCount === 0 && summary.dieselUsedTodayLitres === 0 && summary.monthExpenseTotal === 0 && summary.activeRentalUsageCount === 0 && summary.maintenanceRecordsThisMonth === 0;

  return <section className="dashboard-summary panel" aria-label="Dashboard summary">
    <div className="section-heading dashboard-summary-heading"><div><p className="eyebrow">Operations overview</p><h2>Dashboard summary</h2><p>Read-only totals from the current operational records.</p></div><button type="button" onClick={() => void load()} disabled={loading}>{loading ? 'Loading...' : 'Refresh summary'}</button></div>
    {loading && <p role="status">Loading dashboard summary...</p>}
    {error && <p className="notice error" role="alert">Dashboard summary unavailable: {error} <button type="button" onClick={() => void load()}>Retry</button></p>}
    {!loading && !error && summary && <><div className="dashboard-card-grid">{cards.map(card => <article className={`dashboard-summary-card ${card.accent}`} key={card.label}><span>{card.label}</span><strong>{card.value}</strong><small>{card.note}</small></article>)}</div>{noActivity && <p className="empty dashboard-empty">No DPR, diesel, expense, rental, or maintenance activity has been recorded for the current periods.</p>}</>}
  </section>;
}

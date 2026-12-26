export type Lookup = { id: number; name: string; type?: string; companyId?: number; projectId?: number; startDate?: string; companyName?: string; companyType?: string; monthlyRentalAmount?: number | null };
export type AppRole = 'ADMIN' | 'MANAGER' | 'RECORDER' | 'VIEWER';
export type AuthUser = { id: number; username: string; email: string | null; role: AppRole };
export type AuthStatus = { setupRequired: boolean; bootstrapConfigured: boolean; authenticated: boolean; user: AuthUser | null; expiresAt: string | null };
export type AuthSession = { user: AuthUser; expiresAt: string };
export type ManagedUser = { id: number; username: string; email: string | null; role: AppRole; active: boolean; createdAt: string };
export type DashboardSummary = { asOfDate: string; monthStart: string; todayDprCount: number; activeVehicleCount: number; dieselUsedTodayLitres: number; monthExpenseTotal: number; activeRentalUsageCount: number; maintenanceRecordsThisMonth: number };
export type PersonLookup = Lookup & { aadhaarNumber?: string; bankAccountNumber?: string; bankIfscCode?: string; panCardNumber?: string; aadhaarDocumentId?: number; bankDocumentId?: number; panCardDocumentId?: number };
export type Masters = { companies: Lookup[]; machines: Lookup[]; projects: Lookup[]; locations: Lookup[]; users: Lookup[]; persons: Lookup[]; vendors: Lookup[] };
export type WorkLocation = { locationId: number | null; endLocationId: number | null; side: string | null; shift: string | null; locationText: string | null; endLocationText: string | null };
export type WorkAllocation = { companyId: number; quantity: number; trips: number | null; shift: string | null; remarks: string | null };
export type Row = { machineId: number; shift: string; workingDay: number | null; totalTrips: number | null; issue: boolean; issueDescription: string | null; otherRemarks: string | null; engineerId: number | null; supervisorId: number | null; personId: number | null; companyId: number | null; locationId: number | null; endLocationId: number | null; workDescription: string | null; startingReading: number | null; closingReading: number | null; workStatus: string; locations: WorkLocation[]; allocations: WorkAllocation[]; dieselMorningLitres: number | null; dieselNightLitres: number | null; dieselTotalLitres: number | null };
export type DprImage = { id: number; fileName: string; contentType: string; fileSize: number; createdAt: string };
export type Report = { id: number; reportDate: string; projectId: number; preparedBy: number; remarks: string | null; status: string; rows: Row[]; images?: DprImage[] };
export type VehicleDprHistory = { machineId: number; machineName: string; measurementType: string; companyName: string; fromDate: string; toDate: string; shift: string | null; companies: Lookup[]; locations: Lookup[]; persons: Lookup[]; items: Array<{ reportDate: string; projectName: string; row: Row }> };
export type DieselIssue = { id: number; machineId: number; machineName: string; companyName: string; companyType: string; shift: string | null; quantityLitres: number; issuedBy: number; remarks: string | null };
export type DieselDay = { totalLitres: number; morningLitres: number; nightLitres: number; unknownLitres: number; issues: DieselIssue[]; openingStockLitres: number; availableStockLitres: number };
export type DieselRange = { fromDate: string; toDate: string; openingStockLitres: number; morningLitres: number; nightLitres: number; unknownLitres: number; usedDieselLitres: number; availableStockLitres: number; days: Array<{ issueDate: string; openingStockLitres: number; morningLitres: number; nightLitres: number; unknownLitres: number; usedDieselLitres: number; availableStockLitres: number }> };
export type DieselVehicleRange = { machineId: number; machineName: string; companyName: string; fromDate: string; toDate: string; morningLitres: number; nightLitres: number; unknownLitres: number; totalLitres: number; days: Array<{ issueDate: string; morningLitres: number; nightLitres: number; unknownLitres: number; totalLitres: number }> };
export const today = () => { const d = new Date(); return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`; };
export const litres = (n: number) => (Math.abs(n) < 0.0005 ? 0 : n).toLocaleString(undefined, { minimumFractionDigits: 3, maximumFractionDigits: 3 });
export const tableScrollClass = (rowCount: number) => rowCount > 10 ? 'table-scroll data-table-scroll' : 'table-scroll';
export class ApiError extends Error { constructor(message: string, public status: number) { super(message); } }
export type PersonDocumentType = 'AADHAAR' | 'BANK' | 'PAN';
export function personDocumentUrl(personId: number, documentType: PersonDocumentType) { return `/api/masters/persons/${personId}/documents/${documentType}`; }
export async function uploadPersonDocument(personId: number, documentType: PersonDocumentType, file: File) {
  const data = new FormData(); data.append('image', file);
  return api(`masters/persons/${personId}/documents/${documentType}`, 'PUT', data);
}
export type ExpenseReceipt = { id: number; expenseId: number; fileName: string; contentType: string; fileSize: number; createdAt: string };
export function expenseReceiptUrl(expenseId: number) { return `/api/expenses/${expenseId}/receipt`; }
export async function uploadExpenseReceipt(expenseId: number, file: File) {
  const data = new FormData(); data.append('file', file);
  return api<ExpenseReceipt>(`expenses/${expenseId}/receipt`, 'PUT', data);
}
export type ReimbursementAttachment = { id: number; expenseId: number | null; transferId: number | null; fileName: string; contentType: string; fileSize: number; createdAt: string };
export type ReimbursementLedgerEntry = {
  expenseId: number | null; transferId: number | null; date: string; personId: number; employeeName: string;
  projectId: number | null; projectName: string | null; entryType: 'EMPLOYEE_SPENT' | 'COMPANY_TRANSFER'; description: string;
  employeeSpent: number; companyTransfer: number; runningBalance: number; paymentMode: string | null; transactionDetails: string | null;
  status: string; attachment: ReimbursementAttachment | null; receipt: ExpenseReceipt | null;
};
export type ReimbursementLedger = { items: ReimbursementLedgerEntry[]; employeeSpent: number; companyTransferred: number; balance: number; status: string };
export type ReimbursementTransfer = { id: number; personId: number; employeeName: string; projectId: number | null; projectName: string | null; transferDate: string; amount: number; paymentMode: string; transactionDetails: string | null; notes: string | null; createdBy: number; createdAt: string; updatedAt: string; attachment: ReimbursementAttachment | null };
export type ReimbursementPartySuggestion = { id: number; displayName: string; partyType: 'EMPLOYEE' | 'VENDOR_PAYEE' | 'DYNAMIC_NAME' };
export type PartySpendingLedgerEntry = { expenseId: number | null; transferId: number | null; partyId: number; date: string; createdAt: string; partyName: string; partyType: ReimbursementPartySuggestion['partyType']; projectId: number | null; projectName: string | null; description: string; employeeSpent: number; companyTransfer: number; runningBalance: number; entryType: 'EMPLOYEE_SPENT' | 'COMPANY_TRANSFER'; paymentMode: string | null; transactionDetails: string | null; transactionNumber: string | null; status: string; attachment: ReimbursementAttachment | null; receipt: ExpenseReceipt | null };
export type PartySpendingLedger = { items: PartySpendingLedgerEntry[]; partyId: number | null; partyName: string | null; partyType: ReimbursementPartySuggestion['partyType'] | null; totalSpent: number; totalTransferred: number; balance: number; status: string; partyRole: string | null };
export function reimbursementPartyAttachmentUrl(expenseId: number) { return `/api/expenses/${expenseId}/reimbursement-attachment`; }
export async function reimbursementPartySuggestions(query = '') { return api<ReimbursementPartySuggestion[]>(`reimbursement-parties/suggestions?query=${encodeURIComponent(query)}`); }
export async function partySpendingLedger(partyId: number | null, fromDate?: string, toDate?: string, projectId?: string) {
  const query = new URLSearchParams(); if (partyId) query.set('partyId', String(partyId)); if (fromDate) query.set('fromDate', fromDate); if (toDate) query.set('toDate', toDate); if (projectId) query.set('projectId', projectId);
  return api<PartySpendingLedger>(`reimbursement-party-ledger?${query.toString()}`);
}
export function reimbursementExpenseAttachmentUrl(expenseId: number) { return `/api/expenses/${expenseId}/reimbursement-attachment`; }
export function reimbursementTransferAttachmentUrl(transferId: number) { return `/api/reimbursement-transfers/${transferId}/attachment`; }
export async function uploadExpenseReimbursementAttachment(expenseId: number, file: File) {
  const data = new FormData(); data.append('file', file);
  return api<ReimbursementAttachment>(`expenses/${expenseId}/reimbursement-attachment`, 'PUT', data);
}
export async function uploadTransferReimbursementAttachment(transferId: number, file: File) {
  const data = new FormData(); data.append('file', file);
  return api<ReimbursementAttachment>(`reimbursement-transfers/${transferId}/attachment`, 'PUT', data);
}
export async function api<T>(path: string, method = 'GET', body?: unknown, signal?: AbortSignal): Promise<T> {
  const isFormData = typeof FormData !== 'undefined' && body instanceof FormData;
  const response = await fetch(`/api/${path}`, { method, credentials: 'same-origin', headers: body && !isFormData ? { 'Content-Type': 'application/json' } : undefined, body: body ? (isFormData ? body as FormData : JSON.stringify(body)) : undefined, signal });
  if (!response.ok) {
    if (response.status === 401 && typeof window !== 'undefined' && !path.startsWith('auth/')) window.dispatchEvent(new CustomEvent('roadworks-session-expired'));
    const p = await response.json().catch(() => ({}));
    throw new ApiError(p.detail || (p.errors ? Object.values(p.errors).flat().join(' ') : p.title) || `Request failed (${response.status})`, response.status);
  }
  if (response.status === 204) return undefined as T;
  const payload = await response.text();
  return (payload ? JSON.parse(payload) : undefined) as T;
}

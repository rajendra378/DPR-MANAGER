import { useState } from 'react';
import { api, personDocumentUrl, uploadPersonDocument } from './operationsApi';
import type { Lookup, Masters, PersonDocumentType, PersonLookup } from './operationsApi';

type Kind = 'persons' | 'projects' | 'locations';

function imageLink(personId: number, documentType: PersonDocumentType, documentId?: number) {
  return documentId ? <a href={personDocumentUrl(personId, documentType)} target="_blank" rel="noreferrer">View image</a> : <span>Not uploaded</span>;
}

export function MasterRegisters({ m }: { m: Masters }) {
  const [staff, setStaff] = useState<PersonLookup[]>([]), [projects, setProjects] = useState<Lookup[]>([]), [locations, setLocations] = useState<Lookup[]>([]);
  const [loaded, setLoaded] = useState<Record<Kind, boolean>>({ persons: false, projects: false, locations: false });
  const [expanded, setExpanded] = useState<Record<Kind, boolean>>({ persons: true, projects: true, locations: true });
  const [loading, setLoading] = useState<Kind | null>(null), [error, setError] = useState('');
  const [editing, setEditing] = useState<{ kind: Kind; id: number } | null>(null);
  const [editName, setEditName] = useState(''), [editType, setEditType] = useState(''), [editDate, setEditDate] = useState(''), [editProjectId, setEditProjectId] = useState(0), [saving, setSaving] = useState(false);
  const [editAadhaarNumber, setEditAadhaarNumber] = useState(''), [editAadhaarImage, setEditAadhaarImage] = useState<File | null>(null);
  const [editBankAccountNumber, setEditBankAccountNumber] = useState(''), [editBankIfscCode, setEditBankIfscCode] = useState(''), [editBankImage, setEditBankImage] = useState<File | null>(null);
  const [editPanCardNumber, setEditPanCardNumber] = useState(''), [editPanCardImage, setEditPanCardImage] = useState<File | null>(null);

  async function load(kind: Kind) {
    setLoading(kind); setError('');
    try {
      if (kind === 'persons') setStaff(await api<PersonLookup[]>('masters/persons'));
      else if (kind === 'projects') setProjects(await api<Lookup[]>('masters/projects'));
      else setLocations(await api<Lookup[]>('masters/locations'));
      setLoaded(previous => ({ ...previous, [kind]: true })); setExpanded(previous => ({ ...previous, [kind]: true }));
    } catch (e) { setError((e as Error).message); } finally { setLoading(null); }
  }
  function clearEditStaffDetails() {
    setEditAadhaarNumber(''); setEditAadhaarImage(null); setEditBankAccountNumber(''); setEditBankIfscCode(''); setEditBankImage(null); setEditPanCardNumber(''); setEditPanCardImage(null);
  }
  function openEdit(kind: Kind, item: Lookup) {
    setEditing({ kind, id: item.id }); setEditName(item.name); setEditDate(item.startDate || ''); setEditProjectId(item.projectId || 0); setError('');
    if (kind === 'persons') {
      const person = item as PersonLookup;
      clearEditStaffDetails(); setEditType(person.type || ''); setEditAadhaarNumber(person.aadhaarNumber || ''); setEditBankAccountNumber(person.bankAccountNumber || ''); setEditBankIfscCode(person.bankIfscCode || ''); setEditPanCardNumber(person.panCardNumber || '');
    }
  }
  async function uploadEditedStaffImages(personId: number) {
    const documents: Array<[PersonDocumentType, File | null]> = [['AADHAAR', editAadhaarImage], ['BANK', editBankImage], ['PAN', editPanCardImage]];
    for (const [documentType, file] of documents) if (file) await uploadPersonDocument(personId, documentType, file);
  }
  async function saveEdit() {
    if (!editing) return; setSaving(true); setError('');
    try {
      const body = editing.kind === 'persons'
        ? { name: editName, type: editType, startDate: editDate || null, aadhaarNumber: editAadhaarNumber, bankAccountNumber: editBankAccountNumber, bankIfscCode: editBankIfscCode, panCardNumber: editPanCardNumber }
        : editing.kind === 'projects' ? { name: editName, startDate: editDate || null } : { name: editName, projectId: editProjectId };
      await api(`masters/${editing.kind}/${editing.id}`, 'PUT', body);
      if (editing.kind === 'persons') await uploadEditedStaffImages(editing.id);
      setEditing(null); await load(editing.kind);
    } catch (e) { setError((e as Error).message); } finally { setSaving(false); }
  }
  async function remove(kind: Kind, item: Lookup) {
    if (!window.confirm(`Deactivate ${item.name}? Historical DPR records will be preserved.`)) return;
    try { await api(`masters/${kind}/${item.id}`, 'DELETE'); if (editing?.kind === kind && editing.id === item.id) setEditing(null); await load(kind); }
    catch (e) { setError((e as Error).message); }
  }
  const toggle = (kind: Kind) => setExpanded(previous => ({ ...previous, [kind]: !previous[kind] }));
  const actions = (kind: Kind, title: string) => <div className="registered-companies-actions"><button type="button" className="registered-companies-button" onClick={() => void load(kind)}>{loading === kind ? `Loading ${title.toLowerCase()}...` : title}</button>{loaded[kind] && <button type="button" onClick={() => toggle(kind)}>{expanded[kind] ? 'Collapse' : 'Expand'}</button>}</div>;
  const editButtons = (kind: Kind, item: Lookup) => <><button type="button" onClick={() => openEdit(kind, item)}>Edit</button> <button type="button" onClick={() => void remove(kind, item)}>Delete</button></>;
  return <>
    <section className="panel">{actions('persons', 'Registered staff')}{loaded.persons && expanded.persons && <div className="table-scroll"><table><thead><tr><th>Staff</th><th>Role</th><th>Starting date</th><th>Aadhaar</th><th>Bank details</th><th>PAN</th><th>Edit</th></tr></thead><tbody>{staff.map(item => editing?.kind === 'persons' && editing.id === item.id ? <tr key={item.id} className="inline-company-edit">
      <td><input aria-label={`Edit staff ${item.id}`} required value={editName} onChange={e => setEditName(e.target.value)} /></td>
      <td><input aria-label={`Edit staff role ${item.id}`} required maxLength={100} value={editType} onChange={e => setEditType(e.target.value)} /></td>
      <td><input aria-label={`Edit staff starting date ${item.id}`} type="date" value={editDate} onChange={e => setEditDate(e.target.value)} /></td>
      <td><input aria-label={`Edit Aadhaar number ${item.id}`} placeholder="Enter Aadhaar number" maxLength={50} value={editAadhaarNumber} onChange={e => setEditAadhaarNumber(e.target.value)} /><input aria-label={`Replace Aadhaar image ${item.id}`} type="file" accept="image/jpeg,image/png,image/webp,image/gif" onChange={e => setEditAadhaarImage(e.target.files?.[0] || null)} /></td>
      <td><input aria-label={`Edit bank account number ${item.id}`} placeholder="Enter bank account number" maxLength={50} value={editBankAccountNumber} onChange={e => setEditBankAccountNumber(e.target.value)} /><input aria-label={`Edit bank IFSC code ${item.id}`} placeholder="Enter IFSC code" maxLength={20} value={editBankIfscCode} onChange={e => setEditBankIfscCode(e.target.value)} /><input aria-label={`Replace bank image ${item.id}`} type="file" accept="image/jpeg,image/png,image/webp,image/gif" onChange={e => setEditBankImage(e.target.files?.[0] || null)} /></td>
      <td><input aria-label={`Edit PAN number ${item.id}`} placeholder="Enter PAN card number" maxLength={50} value={editPanCardNumber} onChange={e => setEditPanCardNumber(e.target.value)} /><input aria-label={`Replace PAN image ${item.id}`} type="file" accept="image/jpeg,image/png,image/webp,image/gif" onChange={e => setEditPanCardImage(e.target.files?.[0] || null)} /></td>
      <td><button className="primary" type="button" disabled={saving} onClick={() => void saveEdit()}>Save</button> <button type="button" disabled={saving} onClick={() => setEditing(null)}>Cancel</button></td>
    </tr> : <tr key={item.id}><td>{item.name}</td><td>{item.type || 'Not recorded'}</td><td>{item.startDate || 'Not recorded'}</td><td><div>{item.aadhaarNumber || 'Not recorded'}</div>{imageLink(item.id, 'AADHAAR', item.aadhaarDocumentId)}</td><td><div>{item.bankAccountNumber || 'Account not recorded'}</div><div>{item.bankIfscCode || 'IFSC not recorded'}</div>{imageLink(item.id, 'BANK', item.bankDocumentId)}</td><td><div>{item.panCardNumber || 'Not recorded'}</div>{imageLink(item.id, 'PAN', item.panCardDocumentId)}</td><td>{editButtons('persons', item)}</td></tr>)}</tbody></table></div>}</section>
    <section className="panel">{actions('projects', 'Registered projects')}{loaded.projects && expanded.projects && <div className="table-scroll"><table><thead><tr><th>Project</th><th>Starting date</th><th>Edit</th></tr></thead><tbody>{projects.map(item => editing?.kind === 'projects' && editing.id === item.id ? <tr key={item.id} className="inline-company-edit"><td><input aria-label={`Edit project ${item.id}`} value={editName} onChange={e => setEditName(e.target.value)} /></td><td><input type="date" value={editDate} onChange={e => setEditDate(e.target.value)} /></td><td><button className="primary" type="button" disabled={saving} onClick={() => void saveEdit()}>Save</button> <button type="button" onClick={() => setEditing(null)}>Cancel</button></td></tr> : <tr key={item.id}><td>{item.name}</td><td>{item.startDate || 'Not recorded'}</td><td>{editButtons('projects', item)}</td></tr>)}</tbody></table></div>}</section>
    <section className="panel">{actions('locations', 'Registered locations')}{loaded.locations && expanded.locations && <div className="table-scroll"><table><thead><tr><th>Location</th><th>Project</th><th>Edit</th></tr></thead><tbody>{locations.map(item => editing?.kind === 'locations' && editing.id === item.id ? <tr key={item.id} className="inline-company-edit"><td><input aria-label={`Edit location ${item.id}`} value={editName} onChange={e => setEditName(e.target.value)} /></td><td><select value={editProjectId || ''} onChange={e => setEditProjectId(Number(e.target.value))}><option value="">Select project...</option>{m.projects.map(project => <option key={project.id} value={project.id}>{project.name}</option>)}</select></td><td><button className="primary" type="button" disabled={saving} onClick={() => void saveEdit()}>Save</button> <button type="button" onClick={() => setEditing(null)}>Cancel</button></td></tr> : <tr key={item.id}><td>{item.name}</td><td>{m.projects.find(project => project.id === item.projectId)?.name || 'Not recorded'}</td><td>{editButtons('locations', item)}</td></tr>)}</tbody></table></div>}</section>
    {error && <p className="notice error" role="alert">{error}</p>}
  </>;
}

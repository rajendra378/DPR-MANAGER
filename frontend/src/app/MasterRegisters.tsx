import { useState } from 'react';
import { api } from './operationsApi';
import type { Lookup, Masters } from './operationsApi';

type Kind = 'persons' | 'projects' | 'locations';

export function MasterRegisters({ m }: { m: Masters }) {
  const [staff, setStaff] = useState<Lookup[]>([]), [projects, setProjects] = useState<Lookup[]>([]), [locations, setLocations] = useState<Lookup[]>([]);
  const [loaded, setLoaded] = useState<Record<Kind, boolean>>({ persons: false, projects: false, locations: false });
  const [expanded, setExpanded] = useState<Record<Kind, boolean>>({ persons: true, projects: true, locations: true });
  const [loading, setLoading] = useState<Kind | null>(null), [error, setError] = useState('');
  const [editing, setEditing] = useState<{ kind: Kind; id: number } | null>(null);
  const [editName, setEditName] = useState(''), [editType, setEditType] = useState('ENGINEER'), [editDate, setEditDate] = useState(''), [editProjectId, setEditProjectId] = useState(0), [saving, setSaving] = useState(false);

  async function load(kind: Kind) {
    setLoading(kind); setError('');
    try {
      const data = await api<Lookup[]>(`masters/${kind}`);
      if (kind === 'persons') setStaff(data); else if (kind === 'projects') setProjects(data); else setLocations(data);
      setLoaded(previous => ({ ...previous, [kind]: true })); setExpanded(previous => ({ ...previous, [kind]: true }));
    } catch (e) { setError((e as Error).message); } finally { setLoading(null); }
  }
  function openEdit(kind: Kind, item: Lookup) {
    setEditing({ kind, id: item.id }); setEditName(item.name); setEditType(item.type || 'ENGINEER'); setEditDate(item.startDate || ''); setEditProjectId(item.projectId || 0); setError('');
  }
  async function saveEdit() {
    if (!editing) return; setSaving(true); setError('');
    try {
      const body = editing.kind === 'persons' ? { name: editName, type: editType } : editing.kind === 'projects' ? { name: editName, startDate: editDate || null } : { name: editName, projectId: editProjectId };
      await api(`masters/${editing.kind}/${editing.id}`, 'PUT', body);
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
    <section className="panel">{actions('persons','Registered staff')}{loaded.persons && expanded.persons && <div className="table-scroll"><table><thead><tr><th>Staff</th><th>Role</th><th>Edit</th></tr></thead><tbody>{staff.map(item => editing?.kind === 'persons' && editing.id === item.id ? <tr key={item.id} className="inline-company-edit"><td><input aria-label={`Edit staff ${item.id}`} value={editName} onChange={e => setEditName(e.target.value)} /></td><td><select value={editType} onChange={e => setEditType(e.target.value)}><option value="ENGINEER">Engineer</option><option value="SUPERVISOR">Supervisor</option><option value="OPERATOR">Operator</option><option value="OTHER">Other staff</option></select></td><td><button className="primary" type="button" disabled={saving} onClick={() => void saveEdit()}>Save</button> <button type="button" onClick={() => setEditing(null)}>Cancel</button></td></tr> : <tr key={item.id}><td>{item.name}</td><td>{item.type}</td><td>{editButtons('persons',item)}</td></tr>)}</tbody></table></div>}</section>
    <section className="panel">{actions('projects','Registered projects')}{loaded.projects && expanded.projects && <div className="table-scroll"><table><thead><tr><th>Project</th><th>Starting date</th><th>Edit</th></tr></thead><tbody>{projects.map(item => editing?.kind === 'projects' && editing.id === item.id ? <tr key={item.id} className="inline-company-edit"><td><input aria-label={`Edit project ${item.id}`} value={editName} onChange={e => setEditName(e.target.value)} /></td><td><input type="date" value={editDate} onChange={e => setEditDate(e.target.value)} /></td><td><button className="primary" type="button" disabled={saving} onClick={() => void saveEdit()}>Save</button> <button type="button" onClick={() => setEditing(null)}>Cancel</button></td></tr> : <tr key={item.id}><td>{item.name}</td><td>{item.startDate || 'Not recorded'}</td><td>{editButtons('projects',item)}</td></tr>)}</tbody></table></div>}</section>
    <section className="panel">{actions('locations','Registered locations')}{loaded.locations && expanded.locations && <div className="table-scroll"><table><thead><tr><th>Location</th><th>Project</th><th>Edit</th></tr></thead><tbody>{locations.map(item => editing?.kind === 'locations' && editing.id === item.id ? <tr key={item.id} className="inline-company-edit"><td><input aria-label={`Edit location ${item.id}`} value={editName} onChange={e => setEditName(e.target.value)} /></td><td><select value={editProjectId || ''} onChange={e => setEditProjectId(Number(e.target.value))}><option value="">Select project...</option>{m.projects.map(project => <option key={project.id} value={project.id}>{project.name}</option>)}</select></td><td><button className="primary" type="button" disabled={saving} onClick={() => void saveEdit()}>Save</button> <button type="button" onClick={() => setEditing(null)}>Cancel</button></td></tr> : <tr key={item.id}><td>{item.name}</td><td>{m.projects.find(project => project.id === item.projectId)?.name || 'Not recorded'}</td><td>{editButtons('locations',item)}</td></tr>)}</tbody></table></div>}</section>
    {error && <p className="notice error" role="alert">{error}</p>}
  </>;
}

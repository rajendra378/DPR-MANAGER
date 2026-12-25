import { useEffect, useState } from 'react';
import type { FormEvent } from 'react';
import { api, tableScrollClass } from './operationsApi';
import type { AppRole, ManagedUser } from './operationsApi';

const roles: AppRole[] = ['ADMIN', 'MANAGER', 'RECORDER', 'VIEWER'];

export function UserManagement() {
  const [users, setUsers] = useState<ManagedUser[]>([]), [username, setUsername] = useState(''), [email, setEmail] = useState(''), [password, setPassword] = useState(''), [role, setRole] = useState<AppRole>('RECORDER');
  const [resetId, setResetId] = useState<number | null>(null), [resetPassword, setResetPassword] = useState(''), [error, setError] = useState(''), [message, setMessage] = useState(''), [busy, setBusy] = useState(false);
  async function load() {
    setError('');
    try { setUsers(await api<ManagedUser[]>('users')); } catch (e) { setError((e as Error).message); }
  }
  useEffect(() => { void load(); }, []);
  async function create(event: FormEvent<HTMLFormElement>) {
    event.preventDefault(); setError(''); setMessage('');
    if (role === 'ADMIN' && !window.confirm('Create another ADMIN account? This gives the user full access to Setup, sensitive staff documents and user management.')) return;
    setBusy(true);
    try { await api<ManagedUser>('users', 'POST', { username, email: email || null, password, role }); setUsername(''); setEmail(''); setPassword(''); setRole('RECORDER'); setMessage('User created. The password is not displayed or stored in the browser.'); await load(); }
    catch (e) { setError((e as Error).message); }
    finally { setBusy(false); }
  }
  async function changeRole(user: ManagedUser, nextRole: AppRole) {
    if (nextRole === user.role) return;
    if (user.role === 'ADMIN' && nextRole !== 'ADMIN' && !window.confirm(`Remove Admin role from ${user.username}? The last active Admin cannot be removed.`)) return;
    setError(''); setMessage('');
    try { await api<ManagedUser>(`users/${user.id}/role`, 'PUT', { role: nextRole }); setMessage(`Role updated for ${user.username}.`); await load(); }
    catch (e) { setError((e as Error).message); }
  }
  async function setActive(user: ManagedUser) {
    const action = user.active ? 'deactivate' : 'activate';
    if (!window.confirm(`${action[0].toUpperCase()}${action.slice(1)} ${user.username}?`)) return;
    setError(''); setMessage('');
    try { await api<ManagedUser>(`users/${user.id}/status`, 'PUT', { active: !user.active }); setMessage(`User ${action}d.`); await load(); }
    catch (e) { setError((e as Error).message); }
  }
  async function reset(user: ManagedUser) {
    if (!resetPassword) { setError('Enter a new password before resetting.'); return; }
    setError(''); setMessage('');
    try { await api(`users/${user.id}/reset-password`, 'POST', { password: resetPassword }); setResetId(null); setResetPassword(''); setMessage(`Password reset for ${user.username}. Existing sessions were revoked.`); }
    catch (e) { setError((e as Error).message); }
  }
  return <>
    <section className="panel user-management-panel"><div className="section-heading"><div><h2>User management</h2><p>Admin-only account and role controls. Passwords are hashed server-side and never shown after entry.</p></div></div>
      {error && <p className="notice error" role="alert">{error}</p>}{message && <p className="notice" role="status">{message}</p>}
      <form onSubmit={create}><fieldset disabled={busy}><div className="form-grid"><label>Username<input required maxLength={100} autoComplete="off" value={username} onChange={e => setUsername(e.target.value)} /></label><label>Email (optional)<input type="email" maxLength={254} autoComplete="off" value={email} onChange={e => setEmail(e.target.value)} /></label><label>Temporary password<input type="password" minLength={8} required autoComplete="new-password" value={password} onChange={e => setPassword(e.target.value)} /></label><label>Role<select value={role} onChange={e => setRole(e.target.value as AppRole)}>{roles.map(item => <option key={item} value={item}>{item}</option>)}</select></label></div><button className="primary">{busy ? 'Creating...' : 'Create user'}</button></fieldset></form>
    </section>
    <section className="panel"><div className="section-heading"><div><h2>Accounts</h2><p>Deactivation revokes existing sessions. The last active Admin is protected.</p></div><button type="button" onClick={() => void load()}>Refresh users</button></div><div className={tableScrollClass(users.length)}><table><thead><tr><th>Username</th><th>Email</th><th>Role</th><th>Status</th><th>Created</th><th>Actions</th></tr></thead><tbody>{users.map(user => <tr key={user.id}><td>{user.username}</td><td>{user.email || 'Not recorded'}</td><td><select aria-label={`Role for ${user.username}`} value={user.role} onChange={e => void changeRole(user, e.target.value as AppRole)}>{roles.map(item => <option key={item} value={item}>{item}</option>)}</select></td><td>{user.active ? 'Active' : 'Inactive'}</td><td>{new Date(user.createdAt).toLocaleString()}</td><td><button type="button" onClick={() => void setActive(user)}>{user.active ? 'Deactivate' : 'Activate'}</button>{resetId === user.id ? <span className="inline-reset"><input type="password" minLength={8} placeholder="New password" value={resetPassword} onChange={e => setResetPassword(e.target.value)} /><button type="button" className="primary" onClick={() => void reset(user)}>Save password</button><button type="button" onClick={() => { setResetId(null); setResetPassword(''); }}>Cancel</button></span> : <button type="button" onClick={() => { setResetId(user.id); setResetPassword(''); }}>Reset password</button>}</td></tr>)}</tbody></table></div>{!users.length && <p className="empty">No authenticated user accounts found.</p>}</section>
  </>;
}

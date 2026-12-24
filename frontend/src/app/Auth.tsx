import { useEffect, useState } from 'react';
import type { FormEvent } from 'react';
import { api } from './operationsApi';
import type { AuthSession, AuthStatus, AuthUser, ManagedUser } from './operationsApi';
import { OperationsApp } from './OperationsApp';

function Login({ onLogin, notice }: { onLogin: (session: AuthSession) => void; notice: string }) {
  const [identifier, setIdentifier] = useState(''), [password, setPassword] = useState(''), [error, setError] = useState(''), [busy, setBusy] = useState(false);
  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault(); setBusy(true); setError('');
    try { onLogin(await api<AuthSession>('auth/login', 'POST', { identifier, password })); }
    catch (e) { setError((e as Error).message); }
    finally { setBusy(false); }
  }
  return <main className="auth-shell"><section className="auth-card panel"><div className="site-brand auth-brand"><div className="brand-mark">RW</div><div className="brand-copy"><strong>RoadWorks</strong><span>Fleet &amp; DPR</span></div></div><p className="eyebrow">Secure operations access</p><h1>Sign in</h1><p className="auth-intro">Use your username or email to access the construction operations workspace.</p>{notice && <p className="notice" role="status">{notice}</p>}{error && <p className="notice error" role="alert">{error}</p>}<form onSubmit={submit}><label>Username or email<input autoComplete="username" required value={identifier} onChange={e => setIdentifier(e.target.value)} /></label><label>Password<input type="password" autoComplete="current-password" required value={password} onChange={e => setPassword(e.target.value)} /></label><button className="primary auth-submit" disabled={busy}>{busy ? 'Signing in...' : 'Sign in'}</button></form></section></main>;
}

function FirstAdmin({ onComplete, configured }: { onComplete: (user: ManagedUser) => void; configured: boolean }) {
  const [secret, setSecret] = useState(''), [username, setUsername] = useState(''), [email, setEmail] = useState(''), [password, setPassword] = useState(''), [confirm, setConfirm] = useState(''), [error, setError] = useState(''), [busy, setBusy] = useState(false);
  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault(); setError('');
    if (password !== confirm) { setError('Passwords do not match.'); return; }
    setBusy(true);
    try { onComplete(await api<ManagedUser>('auth/bootstrap', 'POST', { bootstrapSecret: secret, username, email: email || null, password })); }
    catch (e) { setError((e as Error).message); }
    finally { setBusy(false); }
  }
  return <main className="auth-shell"><section className="auth-card panel"><div className="site-brand auth-brand"><div className="brand-mark">RW</div><div className="brand-copy"><strong>RoadWorks</strong><span>Fleet &amp; DPR</span></div></div><p className="eyebrow">One-time secure setup</p><h1>Create first Admin</h1>{!configured ? <p className="notice error" role="alert">First-admin setup is not configured on the server. Set the <code>Auth__BootstrapSecret</code> environment variable, then reload this page.</p> : <><p className="auth-intro">This setup is available only while no active login account exists. The bootstrap secret stays on the server and is never stored in the browser.</p>{error && <p className="notice error" role="alert">{error}</p>}<form onSubmit={submit}><label>Server bootstrap secret<input type="password" autoComplete="off" required value={secret} onChange={e => setSecret(e.target.value)} /></label><label>Username<input autoComplete="username" required maxLength={100} value={username} onChange={e => setUsername(e.target.value)} /></label><label>Email (optional)<input type="email" autoComplete="email" maxLength={254} value={email} onChange={e => setEmail(e.target.value)} /></label><label>Password<input type="password" autoComplete="new-password" minLength={8} required value={password} onChange={e => setPassword(e.target.value)} /></label><label>Confirm password<input type="password" autoComplete="new-password" minLength={8} required value={confirm} onChange={e => setConfirm(e.target.value)} /></label><button className="primary auth-submit" disabled={busy}>{busy ? 'Creating Admin...' : 'Create first Admin'}</button></form></>}</section></main>;
}

export function AuthGate() {
  const [status, setStatus] = useState<AuthStatus | null>(null), [loading, setLoading] = useState(true), [error, setError] = useState(''), [notice, setNotice] = useState('');
  async function loadStatus() {
    setLoading(true); setError('');
    try { setStatus(await api<AuthStatus>('auth/status')); }
    catch (e) { setError((e as Error).message); }
    finally { setLoading(false); }
  }
  useEffect(() => { void loadStatus(); }, []);
  useEffect(() => {
    const onExpired = () => { setNotice('Your session expired. Sign in again to continue.'); setStatus(current => current ? { ...current, authenticated: false, user: null, expiresAt: null } : current); };
    window.addEventListener('roadworks-session-expired', onExpired); return () => window.removeEventListener('roadworks-session-expired', onExpired);
  }, []);
  if (loading) return <main className="auth-shell"><section className="auth-card panel"><p role="status">Checking secure session...</p></section></main>;
  if (error) return <main className="auth-shell"><section className="auth-card panel"><h1>RoadWorks</h1><p className="notice error" role="alert">{error}</p><button className="primary" onClick={() => void loadStatus()}>Retry connection</button></section></main>;
  if (!status) return null;
  if (status.setupRequired) return <FirstAdmin configured={status.bootstrapConfigured} onComplete={() => { setNotice('First Admin created. Sign in with the new account.'); setStatus({ ...status, setupRequired: false, authenticated: false, user: null }); }} />;
  if (!status.authenticated || !status.user) return <Login notice={notice} onLogin={session => { setNotice(''); setStatus({ ...status, authenticated: true, user: session.user, expiresAt: session.expiresAt }); }} />;
  return <OperationsApp user={status.user} onLogout={async () => { await api('auth/logout', 'POST'); setStatus({ ...status, authenticated: false, user: null, expiresAt: null }); setNotice('You have been signed out.'); }} />;
}

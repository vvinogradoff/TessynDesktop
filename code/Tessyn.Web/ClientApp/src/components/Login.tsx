import { useState } from 'react';
import type { FormEvent } from 'react';
import { ApiError } from '../api/rpc';
import { useApp } from '../state/AppContext';
import { ErrorNote } from './site/ErrorNote';
import { errorText } from './site/errorText';
import { Page } from './site/Page';
import { useSite } from './site/useSite';

/** Shorter waits are over before anybody has chosen a new password. */
const LONG_WAIT_SECONDS = 60;

export function Login() {
	const { actions } = useApp();
	const site = useSite();
	const [email, setEmail] = useState('');
	const [password, setPassword] = useState('');
	const [error, setError] = useState<string | null>(null);
	const [locked, setLocked] = useState(false);
	const [busy, setBusy] = useState(false);

	const submit = async (e: FormEvent) => {
		e.preventDefault();
		setBusy(true);
		setError(null);
		try {
			await actions.login(email.trim(), password);
		} catch (err) {
			setError(errorText(err));
			setLocked(err instanceof ApiError && err.status === 429 && (err.retryAfterSeconds ?? 0) > LONG_WAIT_SECONDS);
		} finally {
			setBusy(false);
		}
	};

	return (
		<Page title="Sign in">
			<form className="site-card" onSubmit={(e) => void submit(e)}>
				<label className="field">Email
					<input type="email" name="email" autoComplete="username" autoCapitalize="none" value={email} onChange={(e) => setEmail(e.target.value)} required />
				</label>
				<label className="field">Password
					<input type="password" name="password" autoComplete="current-password" value={password} onChange={(e) => setPassword(e.target.value)} required />
				</label>
				<ErrorNote text={error} />
				{error !== null && locked && <p className="hint">You don't have to wait: choose a new password with “Forgot password?” below, then you can sign in.</p>}
				<button type="submit" className="btn primary" disabled={busy || !email || !password}>{busy ? 'Signing in…' : 'Sign in'}</button>
			</form>
			<p><a href="#/forgot">Forgot password?</a></p>
			{site?.registrationOpen !== false && <p><a href="#/register">Create an account</a></p>}
		</Page>
	);
}

import { useState } from 'react';
import type { FormEvent } from 'react';
import type { PasswordResult } from '../../api/accounts';
import { ApiError, getTransport } from '../../api/rpc';
import { dropSetPasswordToken } from '../../lib/navigate';
import { useApp } from '../../state/AppContext';
import { ErrorNote } from './ErrorNote';
import { errorText } from './errorText';
import { Page } from './Page';

/** The page a mailed link opens; `token` is null after a reload, since it is only kept in memory. */
export function SetPasswordPage({ token }: { token: string | null }) {
	const { state, actions } = useApp();
	const [password, setPassword] = useState('');
	const [show, setShow] = useState(false);
	const [error, setError] = useState<string | null>(null);
	const [busy, setBusy] = useState(false);
	const [result, setResult] = useState<PasswordResult | null>(null);
	const [expired, setExpired] = useState<string | null>(null);

	const submit = async (e: FormEvent) => {
		e.preventDefault();
		if (!token) return;
		setBusy(true);
		setError(null);
		try {
			const status = await getTransport().setPassword(token, password);
			setResult(status);
			dropSetPasswordToken();
			// A new password ends every sign-in, this browser's too.
			await actions.recheckAccount();
		} catch (err) {
			if (err instanceof ApiError && err.code === 'linkExpired') {
				dropSetPasswordToken();
				setExpired(err.message);
			} else setError(errorText(err));
		} finally {
			setBusy(false);
		}
	};

	if (result === 'approved') {
		return (
			<Page title="Your password is set">
				<p>You can sign in with it now.</p>
				<div className="site-actions"><a className="btn primary" href="#/login">Sign in</a></div>
			</Page>
		);
	}
	if (result === 'pending') {
		return (
			<Page title="Your email is confirmed">
				<p>Your email is confirmed. Your account now waits for approval; you'll get an email.</p>
			</Page>
		);
	}
	if (expired !== null || !token) {
		return (
			<Page title="Choose a password">
				<p className="notice">{expired ?? 'Open the link from your email again, or ask for a new one.'}</p>
				<p>A link works once and only for a limited time.</p>
				{/* The page for a forgotten password is for signed-out people; signed in, the account page sends the link. */}
				<div className="site-actions"><a className="btn primary" href={state.auth === 'in' ? '#/account' : '#/forgot'}>Ask for a new link</a></div>
			</Page>
		);
	}
	return (
		<Page title="Choose a password">
			<form className="site-card" onSubmit={(e) => void submit(e)}>
				<p className="hint" id="password-rule">Use at least 12 characters, and not your email address.</p>
				<div className="password-row">
					<label className="field">Password
						<input type={show ? 'text' : 'password'} name="password" autoComplete="new-password" autoCapitalize="none" autoCorrect="off" spellCheck={false}
							aria-describedby="password-rule" value={password} onChange={(e) => setPassword(e.target.value)} required />
					</label>
					<button type="button" className="btn" aria-pressed={show} onClick={() => setShow((s) => !s)}>{show ? 'Hide' : 'Show'}</button>
				</div>
				<ErrorNote text={error} />
				<button type="submit" className="btn primary" disabled={busy || !password}>{busy ? 'Saving…' : 'Set password'}</button>
			</form>
		</Page>
	);
}

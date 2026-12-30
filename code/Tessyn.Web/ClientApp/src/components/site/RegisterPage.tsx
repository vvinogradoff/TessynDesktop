import { useState } from 'react';
import type { FormEvent } from 'react';
import { ApiError, getTransport } from '../../api/rpc';
import { ErrorNote } from './ErrorNote';
import { errorText } from './errorText';
import { Page } from './Page';
import { useSite } from './useSite';

export function RegisterPage() {
	const site = useSite();
	const [name, setName] = useState('');
	const [email, setEmail] = useState('');
	const [error, setError] = useState<string | null>(null);
	const [busy, setBusy] = useState(false);
	const [sentTo, setSentTo] = useState<string | null>(null);
	const [refused, setRefused] = useState(false);

	const submit = async (e: FormEvent) => {
		e.preventDefault();
		setBusy(true);
		setError(null);
		try {
			await getTransport().register(email.trim(), name.trim());
			setSentTo(email.trim());
		} catch (err) {
			if (err instanceof ApiError && err.code === 'registrationClosed') setRefused(true);
			else setError(errorText(err));
		} finally {
			setBusy(false);
		}
	};

	if (refused || site?.registrationOpen === false) {
		return (
			<Page title="Create an account">
				<p className="notice">Registration is closed at the moment.</p>
				<p><a href="#/login">Sign in</a></p>
			</Page>
		);
	}
	if (sentTo !== null) {
		return (
			<Page title="Check your mail">
				<p>We sent an email to <strong>{sentTo}</strong>.</p>
				<p>The link in it is valid for 24 hours. If it doesn't show up, look in your spam folder.</p>
				<div className="site-actions">
					<button type="button" className="btn" onClick={() => setSentTo(null)}>Use a different address</button>
				</div>
			</Page>
		);
	}
	return (
		<Page title="Create an account">
			<form className="site-card" onSubmit={(e) => void submit(e)}>
				<label className="field">Name
					<input name="name" autoComplete="name" maxLength={80} value={name} onChange={(e) => setName(e.target.value)} required />
				</label>
				<label className="field">Email
					<input type="email" name="email" autoComplete="email" autoCapitalize="none" value={email} onChange={(e) => setEmail(e.target.value)} required />
				</label>
				<p className="hint">The <a href="#/privacy">privacy page</a> says what the server keeps.</p>
				<ErrorNote text={error} />
				<button type="submit" className="btn primary" disabled={busy || !name.trim() || !email.trim()}>{busy ? 'Sending…' : 'Create account'}</button>
			</form>
			<p>Already have an account? <a href="#/login">Sign in</a></p>
		</Page>
	);
}

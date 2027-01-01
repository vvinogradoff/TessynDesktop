import { useState } from 'react';
import type { FormEvent } from 'react';
import { getTransport } from '../../api/rpc';
import { ErrorNote } from './ErrorNote';
import { errorText } from './errorText';
import { Page } from './Page';

export function ForgotPage() {
	const [email, setEmail] = useState('');
	const [error, setError] = useState<string | null>(null);
	const [busy, setBusy] = useState(false);
	const [sent, setSent] = useState(false);

	const submit = async (e: FormEvent) => {
		e.preventDefault();
		setBusy(true);
		setError(null);
		try {
			await getTransport().forgot(email.trim());
			setSent(true);
		} catch (err) {
			setError(errorText(err));
		} finally {
			setBusy(false);
		}
	};

	if (sent) {
		return (
			<Page title="Check your mail">
				<p>If this address has an account, a link is on its way.</p>
				<p>The link is valid for 24 hours. If the email doesn't show up, look in your spam folder.</p>
				<p><a href="#/login">Back to sign in</a></p>
			</Page>
		);
	}
	return (
		<Page title="Forgot password">
			<form className="site-card" onSubmit={(e) => void submit(e)}>
				<label className="field">Email
					<input type="email" name="email" autoComplete="username" autoCapitalize="none" value={email} onChange={(e) => setEmail(e.target.value)} required />
				</label>
				<ErrorNote text={error} />
				<button type="submit" className="btn primary" disabled={busy || !email.trim()}>{busy ? 'Sending…' : 'Send the link'}</button>
			</form>
			<p><a href="#/login">Back to sign in</a></p>
		</Page>
	);
}

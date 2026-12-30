import { useState } from 'react';
import type { FormEvent } from 'react';
import { getTransport } from '../../api/rpc';
import { formatDateTime } from '../../lib/format';
import { useApp } from '../../state/AppContext';
import { ErrorNote } from './ErrorNote';
import { errorText } from './errorText';
import { LinkTokenControl } from './LinkTokenControl';
import { Page } from './Page';
import { useAccountDetails } from './useAccountDetails';

const POLL_MS = 10_000;

export function AccountPage() {
	const { actions } = useApp();
	const { details, error, reload } = useAccountDetails(POLL_MS);
	const [mailSent, setMailSent] = useState(false);
	const [mailError, setMailError] = useState<string | null>(null);
	const [password, setPassword] = useState('');
	const [deleteError, setDeleteError] = useState<string | null>(null);
	const [busy, setBusy] = useState(false);

	const changePassword = async (email: string) => {
		setMailError(null);
		try {
			await getTransport().forgot(email);
			setMailSent(true);
		} catch (e) {
			setMailError(errorText(e));
		}
	};

	const remove = async (e: FormEvent) => {
		e.preventDefault();
		setBusy(true);
		setDeleteError(null);
		try {
			await getTransport().deleteAccount(password);
			actions.accountDeleted();
		} catch (err) {
			setDeleteError(errorText(err));
			setBusy(false);
		}
	};

	return (
		<Page title="Account">
			<ErrorNote text={error} />
			{!details && !error && <p className="hint">Loading…</p>}
			{details && (
				<>
					<dl className="facts">
						<dt>Name</dt><dd>{details.name}</dd>
						<dt>Email</dt><dd>{details.email}</dd>
						<dt>Desktop</dt><dd>{details.desktopOnline ? 'Connected' : 'Not connected'}</dd>
						<dt>Link token</dt><dd>{details.linkTokenCreatedUtc ? 'Made ' + formatDateTime(details.linkTokenCreatedUtc) : details.hasLinkToken ? 'Made' : 'None yet'}</dd>
					</dl>

					<section>
						<h2>Desktop</h2>
						<p><a href="#/connect">How to connect your desktop</a></p>
						<LinkTokenControl replaces={details.hasLinkToken} label={details.hasLinkToken ? 'New link token' : 'Create link token'} onMade={reload} />
					</section>

					<section>
						<h2>Password</h2>
						{mailSent
							? <p role="status">A link to choose a new password is on its way to {details.email}.</p>
							: <button type="button" className="btn" onClick={() => void changePassword(details.email)}>Change password</button>}
						<ErrorNote text={mailError} />
					</section>

					<section>
						<h2>Sign out</h2>
						<p className="hint">Signs you out on all your devices and stops their notifications.</p>
						<button type="button" className="btn" onClick={() => void actions.logout()}>Log out</button>
					</section>

					{!details.isAdmin && (
						<section>
							<h2>Delete account</h2>
							<p>This removes your account, your link token and your notification addresses. Your sessions stay on your PC.</p>
							<form className="delete-form" onSubmit={(e) => void remove(e)}>
								<label className="field">Password
									<input type="password" autoComplete="current-password" value={password} onChange={(e) => setPassword(e.target.value)} required />
								</label>
								<ErrorNote text={deleteError} />
								<button type="submit" className="btn stop" disabled={busy || !password}>Delete account</button>
							</form>
						</section>
					)}
				</>
			)}
		</Page>
	);
}

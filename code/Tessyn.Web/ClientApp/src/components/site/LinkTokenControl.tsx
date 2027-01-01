import { useState } from 'react';
import type { LinkTokenResult } from '../../api/accounts';
import { getTransport } from '../../api/rpc';
import { useApp } from '../../state/AppContext';
import { ConfirmDialog } from '../Dialogs';
import { CopyButton } from './CopyButton';
import { ErrorNote } from './ErrorNote';
import { errorText } from './errorText';

/** Makes a link token and shows it this one time. With `replaces`, a token exists and making another is confirmed first. */
export function LinkTokenControl({ replaces, label, onMade }: { replaces: boolean; label: string; onMade: (made: LinkTokenResult) => void }) {
	const { actions } = useApp();
	const [token, setToken] = useState<string | null>(null);
	const [confirm, setConfirm] = useState(false);
	const [busy, setBusy] = useState(false);
	const [error, setError] = useState<string | null>(null);

	const make = async () => {
		setConfirm(false);
		setBusy(true);
		setError(null);
		try {
			const made = await getTransport().createLinkToken();
			setToken(made.token);
			actions.dispatch({ type: 'linkTokenMade' });
			onMade(made);
		} catch (e) {
			setError(errorText(e));
		} finally {
			setBusy(false);
		}
	};

	return (
		<div className="token-control">
			{token !== null ? (
				<>
					<div className="copy-row">
						<code className="copy-value" data-testid="link-token">{token}</code>
						<CopyButton text={token} what="link token" />
					</div>
					<p className="hint">It is shown only once. Copy it now.</p>
				</>
			) : (
				<button type="button" className={replaces ? 'btn' : 'btn primary'} disabled={busy} onClick={() => (replaces ? setConfirm(true) : void make())}>{busy ? 'Creating…' : label}</button>
			)}
			<ErrorNote text={error} />
			{confirm && (
				<ConfirmDialog title="New link token" message="The desktop that uses the old link token is disconnected. It connects again once you save the new one there."
					confirmLabel="Create new token" onCancel={() => setConfirm(false)} onConfirm={make} />
			)}
		</div>
	);
}

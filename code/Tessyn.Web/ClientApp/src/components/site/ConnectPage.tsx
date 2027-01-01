import { useState } from 'react';
import { useApp } from '../../state/AppContext';
import { CopyButton } from './CopyButton';
import { ErrorNote } from './ErrorNote';
import { LinkTokenControl } from './LinkTokenControl';
import { Page } from './Page';
import { useAccountDetails } from './useAccountDetails';
import { useSite } from './useSite';

const POLL_MS = 3000;

/** FR.38.31: how to get the desktop connected; it notices by itself when that has happened. */
export function ConnectPage() {
	const { actions } = useApp();
	const site = useSite();
	const { details, error, reload } = useAccountDetails(POLL_MS);
	const [tokenUrl, setTokenUrl] = useState<string | null>(null);
	const url = tokenUrl ?? site?.publicUrl ?? window.location.origin;
	const connected = details?.desktopOnline === true;

	return (
		<Page title="Connect your desktop">
			<ol className="steps connect">
				<li>Open Tessyn on your PC.</li>
				<li>Go to <strong>Settings → Web access</strong>.</li>
				<li>Tick <strong>Enable web access</strong>.</li>
				<li>Copy this into <strong>Web server URL</strong>:
					<div className="copy-row"><code className="copy-value">{url}</code><CopyButton text={url} what="web server URL" /></div>
				</li>
				<li>Create the <strong>Link token</strong> and copy it over.
					{details && <LinkTokenControl replaces={details.hasLinkToken} label={details.hasLinkToken ? 'Create new link token' : 'Create link token'}
						onMade={(made) => { setTokenUrl(made.url); reload(); }} />}
				</li>
				<li>Press <strong>Save</strong>.</li>
			</ol>
			<p className="notice">Whoever has this token or your password can control the sessions on your PC.</p>
			<ErrorNote text={error} />
			<p className={connected ? 'connect-status on' : 'connect-status'} role="status">
				<span className={`link-dot ${connected ? 'on' : 'off'}`} aria-hidden="true" />{connected ? 'Connected' : 'Waiting for your desktop…'}
			</p>
			<div className="site-actions">
				{connected
					? <a className="btn primary" href="#/" onClick={() => void actions.resync()}>Open my sessions</a>
					: <a className="btn" href="#/">Later</a>}
			</div>
		</Page>
	);
}

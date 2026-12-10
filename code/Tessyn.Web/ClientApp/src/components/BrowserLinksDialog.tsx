import { useState } from 'react';
import type { FormEvent } from 'react';
import { defaultSettings, loadBrowserLinks, normalizeHostPattern, resetBrowserLinks, saveBrowserLinks, STRATEGIES } from '../lib/browserLinks';
import type { BrowserLinkSettings, BrowserLinkStrategy } from '../lib/browserLinks';
import { Dialog } from './Dialogs';

/** "Open in browser": the hosts whose links skip the iOS app that claims them (GitHub) and the way that is done. Saved on this device at once. */
export function BrowserLinksDialog({ onClose }: { onClose: () => void }) {
	const [settings, setSettings] = useState<BrowserLinkSettings>(loadBrowserLinks);
	const [text, setText] = useState('');
	const [problem, setProblem] = useState('');

	const update = (next: BrowserLinkSettings) => { setSettings(next); saveBrowserLinks(next); };

	const add = (e: FormEvent) => {
		e.preventDefault();
		const host = normalizeHostPattern(text);
		if (!host) { setProblem('Enter a host like github.com or *.example.com'); return; }
		setProblem('');
		setText('');
		if (!settings.hosts.includes(host)) update({ ...settings, hosts: [...settings.hosts, host] });
	};

	return (
		<Dialog title="Open in browser" onClose={onClose}>
			<p>Links to these sites open in the browser instead of the app that claims them (for example the GitHub app).</p>
			<ul className="bl-hosts" data-testid="bl-hosts">
				{settings.hosts.length === 0 && <li className="muted">No sites</li>}
				{settings.hosts.map((h) => (
					<li key={h}><span>{h}</span><button type="button" className="btn small" aria-label={`Remove ${h}`} onClick={() => update({ ...settings, hosts: settings.hosts.filter((x) => x !== h) })}>Remove</button></li>
				))}
			</ul>
			<form onSubmit={add}>
				<label className="field">Add a site
					<input value={text} onChange={(e) => setText(e.target.value)} placeholder="github.com or *.example.com" autoCapitalize="none" autoCorrect="off" inputMode="url" />
				</label>
				{problem && <p className="problem" role="alert">{problem}</p>}
				<div className="dialog-actions"><button type="submit" className="btn small">Add</button></div>
			</form>
			<label className="field">Method
				<select value={settings.strategy} onChange={(e) => update({ ...settings, strategy: e.target.value as BrowserLinkStrategy })}>
					{STRATEGIES.map((s) => <option key={s.id} value={s.id}>{s.label}</option>)}
				</select>
			</label>
			<p className="muted">{STRATEGIES.find((s) => s.id === settings.strategy)?.hint}</p>
			<div className="dialog-actions">
				<button type="button" className="btn" onClick={() => { setSettings(resetBrowserLinks()); setProblem(''); }} disabled={JSON.stringify(settings) === JSON.stringify(defaultSettings())}>Reset to defaults</button>
				<button type="button" className="btn primary" onClick={onClose}>Done</button>
			</div>
		</Dialog>
	);
}

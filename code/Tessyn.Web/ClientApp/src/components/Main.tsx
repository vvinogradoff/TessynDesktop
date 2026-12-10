import { useState } from 'react';
import { useTick } from '../App';
import { actionKeys } from '../lib/delivery';
import { nowMs } from '../state/appState';
import { useApp } from '../state/AppContext';
import { ConfirmDialog } from './Dialogs';
import { PreviewSheet } from './PreviewSheet';
import { SessionsPanel } from './SessionsPanel';
import { SessionView } from './SessionView';
import { SettingsSheet } from './SettingsSheet';
import { BrowserLinksDialog } from './BrowserLinksDialog';
import { Toasts } from './Toasts';
import { TopBar } from './TopBar';
import { UsageStrip } from './UsageStrip';

export function Main() {
	const { state, actions } = useApp();
	useTick(60_000);
	const [settingsOpen, setSettingsOpen] = useState(false);
	const [browserLinksOpen, setBrowserLinksOpen] = useState(false);
	const [confirmCompact, setConfirmCompact] = useState(false);
	const now = nowMs(state);

	return (
		<div className="app">
			<TopBar onSettings={() => setSettingsOpen(true)} onCompact={() => setConfirmCompact(true)} onBrowserLinks={() => setBrowserLinksOpen(true)} />
			<div className="body">
				<SessionView />
				<SessionsPanel nowMs={now} />
			</div>
			<UsageStrip />
			<Toasts />
			{state.preview && <PreviewSheet key={state.preview.handle} target={state.preview} onClose={actions.closePreview} />}
			{browserLinksOpen && <BrowserLinksDialog onClose={() => setBrowserLinksOpen(false)} />}
			{settingsOpen && state.session?.detail && <SettingsSheet onClose={() => setSettingsOpen(false)} />}
			{confirmCompact && (
				<ConfirmDialog title="Compact session" message="Compact this session? The transcript is replaced by a summary." confirmLabel="Compact" actionKey={actionKeys.compact(state.session?.id ?? '')}
					onCancel={() => setConfirmCompact(false)} onConfirm={async () => { if (await actions.compact()) setConfirmCompact(false); }} />
			)}
		</div>
	);
}

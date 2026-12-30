import { useEffect, useRef, useState } from 'react';
import { getPushBackend } from '../api/push';
import { getTransport } from '../api/rpc';
import { canTogglePush, pushMenuLabel } from '../lib/push';
import type { PushState } from '../lib/push';
import { navigate } from '../lib/navigate';
import { useApp } from '../state/AppContext';

export function TopBar({ onSettings, onCompact, onBrowserLinks }: { onSettings: () => void; onCompact: () => void; onBrowserLinks: () => void }) {
	const { state, actions } = useApp();
	const [menu, setMenu] = useState(false);
	const [push, setPush] = useState<PushState>('unsupported');
	const ref = useRef<HTMLDivElement>(null);
	const open = state.session;
	const isAdmin = state.account?.isAdmin === true;
	const [waiting, setWaiting] = useState(0);

	// Nothing announces a new registration to the app, so the number is read when the menu opens.
	useEffect(() => {
		if (!menu || !isAdmin) return;
		let cancelled = false;
		getTransport().adminAccounts().then(
			(accounts) => { if (!cancelled) setWaiting(accounts.filter((a) => a.status === 'pendingApproval').length); },
			() => {},
		);
		return () => { cancelled = true; };
	}, [menu, isAdmin]);

	const show = (hash: string) => { setMenu(false); navigate(hash); };

	useEffect(() => {
		if (!menu) return;
		const close = (e: Event) => { if (!ref.current?.contains(e.target as Node)) setMenu(false); };
		document.addEventListener('pointerdown', close);
		return () => document.removeEventListener('pointerdown', close);
	}, [menu]);

	// The notification state is read each time the menu opens: the permission can change in iOS Settings while the app is running.
	useEffect(() => {
		if (!menu) return;
		let cancelled = false;
		void getPushBackend().read().then((s) => { if (!cancelled) setPush(s); }).catch(() => {});
		return () => { cancelled = true; };
	}, [menu]);

	/** Runs straight from the tap (iOS shows the permission prompt only inside a user gesture), so it must not await anything first. */
	const togglePush = () => {
		const backend = getPushBackend();
		const turningOn = push === 'off';
		setMenu(false);
		(turningOn ? backend.enable() : backend.disable())
			.then((next) => {
				setPush(next);
				if (turningOn && next === 'on') actions.toast('Notifications are on', 'info');
				else if (turningOn && next === 'blocked') actions.toast('Notifications are blocked: allow them for Tessyn in iOS Settings', 'error');
				else if (!turningOn && next === 'off') actions.toast('Notifications are off', 'info');
			})
			.catch((e: unknown) => actions.toast(e instanceof Error ? e.message : 'Could not change notifications', 'error'));
	};

	return (
		<header className="topbar">
			<button type="button" className="icon-btn" aria-label="Sessions" aria-pressed={state.panelOpen} onClick={() => actions.setPanel(!state.panelOpen)}>☰</button>
			<button type="button" className="title-btn" onClick={() => actions.setPanel(true)}>
				{open?.detail?.name ?? (open ? 'Loading…' : 'Tessyn')}
			</button>
			<span className={`link-dot ${state.online ? 'on' : 'off'}`} title={state.online ? 'Desktop online' : 'Desktop offline'} aria-label={state.online ? 'online' : 'offline'} />
			{open?.detail && <button type="button" className="icon-btn" aria-label="Session settings" onClick={onSettings}>⚙</button>}
			<div className="menu-wrap" ref={ref}>
				<button type="button" className="icon-btn" aria-label="Menu" onClick={() => setMenu((m) => !m)}>⋯</button>
				{menu && (
					<div className="menu" role="menu">
						{open?.detail && <button type="button" role="menuitem" onClick={() => { setMenu(false); onCompact(); }}>Compact session…</button>}
						<button type="button" role="menuitem" disabled={!canTogglePush(push)} onClick={togglePush}>{pushMenuLabel(push)}</button>
						<button type="button" role="menuitem" onClick={() => { setMenu(false); onBrowserLinks(); }}>Open in browser…</button>
						<button type="button" role="menuitem" onClick={() => show('#/account')}>Account</button>
						{isAdmin && <button type="button" role="menuitem" onClick={() => show('#/admin')}>Accounts{waiting > 0 && <span className="pill kind-ask">{waiting}</span>}</button>}
						<button type="button" role="menuitem" onClick={() => { setMenu(false); void actions.logout(); }}>Log out</button>
					</div>
				)}
			</div>
		</header>
	);
}

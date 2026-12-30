import { useCallback, useEffect, useState } from 'react';
import type { AdminAccount, AdminChange } from '../../api/accounts';
import { ApiError, getTransport } from '../../api/rpc';
import { adminActions, adminQuestion, splitAccounts, STATUS_LABELS } from '../../lib/adminAccounts';
import type { AdminAction } from '../../lib/adminAccounts';
import { formatDateTime } from '../../lib/format';
import { useApp } from '../../state/AppContext';
import { ConfirmDialog } from '../Dialogs';
import { ErrorNote } from './ErrorNote';
import { errorText } from './errorText';
import { Page } from './Page';

interface Pending { account: AdminAccount; action: AdminAction }

export function AdminPage() {
	const { state, actions } = useApp();
	const [accounts, setAccounts] = useState<AdminAccount[] | null>(null);
	const [error, setError] = useState<string | null>(null);
	const [pending, setPending] = useState<Pending | null>(null);
	const [busyId, setBusyId] = useState<string | null>(null);
	const self = state.account?.email.toLowerCase();

	const load = useCallback(async () => {
		try {
			setAccounts(await getTransport().adminAccounts());
		} catch (e) {
			// No longer an administrator: asking again who is signed in leaves this page.
			if (e instanceof ApiError && e.status === 403) await actions.recheckAccount();
			setError(errorText(e));
		}
	}, [actions]);

	useEffect(() => { void load(); }, [load]);

	const change = async (id: string, what: AdminChange) => {
		setPending(null);
		setError(null);
		setBusyId(id);
		try {
			await getTransport().adminChange(id, what);
		} catch (e) {
			if (e instanceof ApiError && e.status === 403) await actions.recheckAccount();
			// A conflict or an account that is gone: the sentence says so and the list is read again.
			setError(errorText(e));
		}
		await load();
		setBusyId(null);
	};

	const row = (account: AdminAccount) => (
		<li key={account.id} className="account" data-testid="account">
			<div className="account-who">
				<strong>{account.name}</strong>
				<span>{account.email}</span>
			</div>
			<p className="account-facts">
				<span>{STATUS_LABELS[account.status]}</span>
				{account.isAdmin && <span>Administrator</span>}
				<span>Registered {formatDateTime(account.createdUtc)}</span>
				<span>{account.lastSignInUtc ? 'Last sign-in ' + formatDateTime(account.lastSignInUtc) : 'Never signed in'}</span>
				<span>{account.desktopOnline ? 'Desktop connected' : account.hasLinkToken ? 'Desktop offline' : 'No desktop'}</span>
			</p>
			<div className="account-actions">
				{adminActions(account, account.email.toLowerCase() === self).map((action) => (
					<button key={action.label} type="button" className="btn" disabled={busyId === account.id} aria-label={`${action.label} ${account.name}`}
						onClick={() => setPending({ account, action })}>{action.label}</button>
				))}
			</div>
		</li>
	);

	const { waiting, others } = splitAccounts(accounts ?? []);
	return (
		<Page title="Accounts" wide>
			<ErrorNote text={error} />
			{accounts === null && !error && <p className="hint">Loading…</p>}
			{accounts !== null && (
				<>
					<h2>Waiting for approval</h2>
					{waiting.length === 0 ? <p className="hint">Nobody is waiting.</p> : <ul className="accounts">{waiting.map(row)}</ul>}
					<h2>All other accounts</h2>
					{others.length === 0 ? <p className="hint">No other accounts yet.</p> : <ul className="accounts">{others.map(row)}</ul>}
				</>
			)}
			{pending && (
				<ConfirmDialog title={pending.action.label} message={adminQuestion(pending.action.change, pending.account)} confirmLabel={pending.action.label}
					onCancel={() => setPending(null)} onConfirm={() => change(pending.account.id, pending.action.change)} />
			)}
		</Page>
	);
}

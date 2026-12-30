import type { AccountStatus, AdminAccount, AdminChange } from '../api/accounts';

export interface AdminAction { change: AdminChange; label: string }

export const STATUS_LABELS: Record<AccountStatus, string> = {
	unconfirmed: 'Not confirmed',
	pendingApproval: 'Waiting',
	approved: 'Approved',
	rejected: 'Rejected',
	suspended: 'Suspended',
};

/** The changes the server allows from each state (contract section 2). `own`: the account of the administrator who is looking. */
export function adminActions(account: AdminAccount, own: boolean): AdminAction[] {
	const actions: AdminAction[] = [];
	if (account.status === 'pendingApproval') actions.push({ change: 'approve', label: 'Approve' }, { change: 'reject', label: 'Reject' });
	if (account.status === 'rejected') actions.push({ change: 'approve', label: 'Approve' });
	if (account.status === 'suspended') actions.push({ change: 'approve', label: 'Approve again' });
	if (account.status === 'approved' && !own) actions.push({ change: 'suspend', label: 'Suspend' });
	if (!own && !account.isAdmin) actions.push({ change: 'delete', label: 'Delete' });
	return actions;
}

/** The confirmation names the person, so the wrong row is noticed. */
export function adminQuestion(change: AdminChange, account: AdminAccount): string {
	const who = `${account.name} (${account.email})`;
	switch (change) {
		case 'approve': return `Approve ${who}? They get an email and can sign in.`;
		case 'reject': return `Reject ${who}? They are not told.`;
		case 'suspend': return `Suspend ${who}? They are signed out and their desktop is disconnected.`;
		case 'delete': return `Delete ${who}? The account is removed for good.`;
	}
}

/** Who waits for a decision comes first; the order within each part stays the server's (newest first). */
export function splitAccounts(accounts: AdminAccount[]): { waiting: AdminAccount[]; others: AdminAccount[] } {
	return {
		waiting: accounts.filter((a) => a.status === 'pendingApproval'),
		others: accounts.filter((a) => a.status !== 'pendingApproval'),
	};
}

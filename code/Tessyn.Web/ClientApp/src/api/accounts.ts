// The account API of FR.37 (contract section 2). Missing values are left out by the server, never null.

export interface SiteInfo {
	registrationOpen: boolean;
	publicUrl: string;
	operatorName?: string;
	contactEmail?: string;
}

export interface AccountResponse {
	email: string;
	name: string;
	isAdmin: boolean;
	hasLinkToken: boolean;
}

export interface AccountDetails extends AccountResponse {
	createdUtc: string;
	linkTokenCreatedUtc?: string;
	desktopOnline: boolean;
}

export interface LinkTokenResult { token: string; url: string; createdUtc: string }

export type AccountStatus = 'unconfirmed' | 'pendingApproval' | 'approved' | 'rejected' | 'suspended';

export interface AdminAccount {
	id: string;
	email: string;
	name: string;
	status: AccountStatus;
	isAdmin: boolean;
	createdUtc: string;
	confirmedUtc?: string;
	decidedUtc?: string;
	lastSignInUtc?: string;
	hasLinkToken: boolean;
	desktopOnline: boolean;
}

export type AdminChange = 'approve' | 'reject' | 'suspend' | 'delete';

export type PasswordResult = 'approved' | 'pending';

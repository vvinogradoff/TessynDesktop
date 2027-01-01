/** Everything the app keeps in localStorage starts with this (lib/storage.ts). */
const PREFIX = 'tessyn.';
export const OWNER_KEY = PREFIX + 'account';

export const ownerOf = (email: string): string => email.trim().toLowerCase();

/** Removes everything the app has stored in this browser. */
export function forgetStorage(storage: Storage = localStorage): void {
	try {
		const doomed: string[] = [];
		for (let i = 0; i < storage.length; i++) {
			const key = storage.key(i);
			if (key?.startsWith(PREFIX)) doomed.push(key);
		}
		doomed.forEach((k) => storage.removeItem(k));
	} catch { /* storage disabled: nothing was kept */ }
}

/**
 * Says whose data this browser holds. When it was another account's, all of it is removed and the answer is true: the caller then reloads
 * the page, which is the one sure way to lose what is held in memory too. Data from before accounts has no owner and is kept.
 */
export function claimStorage(email: string, storage: Storage = localStorage): boolean {
	try {
		const owner = storage.getItem(OWNER_KEY);
		const next = ownerOf(email);
		if (owner === next) return false;
		if (owner !== null) forgetStorage(storage);
		storage.setItem(OWNER_KEY, next);
		// Only a write that stuck may cause a reload, or the reload would find the old owner again and loop.
		return owner !== null && storage.getItem(OWNER_KEY) === next;
	} catch {
		return false;
	}
}

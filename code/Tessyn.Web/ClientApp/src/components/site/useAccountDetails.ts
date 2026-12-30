import { useCallback, useEffect, useState } from 'react';
import type { AccountDetails } from '../../api/accounts';
import { getTransport } from '../../api/rpc';
import { errorText } from './errorText';

/** The account of GET /api/account, asked again every `everyMs` while the page is visible. */
export function useAccountDetails(everyMs: number): { details: AccountDetails | null; error: string | null; reload: () => void } {
	const [details, setDetails] = useState<AccountDetails | null>(null);
	const [error, setError] = useState<string | null>(null);

	const reload = useCallback(() => {
		getTransport().account().then(
			(d) => { setDetails(d); setError(null); },
			(e: unknown) => setError(errorText(e)),
		);
	}, []);

	useEffect(() => {
		reload();
		const timer = window.setInterval(() => { if (document.visibilityState === 'visible') reload(); }, everyMs);
		return () => window.clearInterval(timer);
	}, [reload, everyMs]);

	return { details, error, reload };
}

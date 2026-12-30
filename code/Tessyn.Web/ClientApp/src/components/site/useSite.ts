import { useEffect, useState } from 'react';
import type { SiteInfo } from '../../api/accounts';
import { getTransport } from '../../api/rpc';

let known: SiteInfo | null = null;

/** What the server says about itself; `undefined` while it is being asked, `null` when it could not be. */
export function useSite(): SiteInfo | null | undefined {
	const [site, setSite] = useState<SiteInfo | null | undefined>(known ?? undefined);
	useEffect(() => {
		if (known) return;
		let cancelled = false;
		getTransport().site().then(
			(s) => { known = s; if (!cancelled) setSite(s); },
			() => { if (!cancelled) setSite(null); },
		);
		return () => { cancelled = true; };
	}, []);
	return site;
}

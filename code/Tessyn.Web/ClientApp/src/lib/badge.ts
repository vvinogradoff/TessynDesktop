/** Opening the app means the notifications were seen: clear the Home Screen badge and the delivered notifications. */
export async function clearNotificationsAndBadge(): Promise<void> {
	try {
		const nav = navigator as Navigator & { clearAppBadge?: () => Promise<void> };
		await nav.clearAppBadge?.();
		if (!('serviceWorker' in navigator)) return;
		const registration = await navigator.serviceWorker.getRegistration();
		const shown = registration ? await registration.getNotifications() : [];
		for (const notification of shown) notification.close();
	} catch { /* a badge is a courtesy: never an error */ }
}

/** Clears now and whenever the app comes back to the foreground. */
export function watchBadge(): void {
	void clearNotificationsAndBadge();
	document.addEventListener('visibilitychange', () => {
		if (document.visibilityState === 'visible') void clearNotificationsAndBadge();
	});
}

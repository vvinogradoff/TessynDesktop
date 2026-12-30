/** Running as an installed Home Screen app (display-mode standalone, or iOS Safari's own flag). */
export function isStandalone(): boolean {
	const nav = navigator as Navigator & { standalone?: boolean };
	return nav.standalone === true || window.matchMedia('(display-mode: standalone)').matches;
}

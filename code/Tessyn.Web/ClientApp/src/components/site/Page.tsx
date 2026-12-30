import { useLayoutEffect, useRef } from 'react';
import type { ReactNode } from 'react';
import { useApp } from '../../state/AppContext';
import { ContactLink } from './ContactLink';
import { REPOSITORY_URL } from './links';
import { useSite } from './useSite';

/**
 * The frame of every page outside the sessions view: a way back, one h1 that takes the focus (a new route or step is then read out, and Tab
 * continues from there), and the footer.
 */
export function Page({ title, tabTitle, wide, children }: { title: string; tabTitle?: string; wide?: boolean; children: ReactNode }) {
	const { state } = useApp();
	const site = useSite();
	const heading = useRef<HTMLHeadingElement>(null);
	const signedIn = state.auth === 'in';
	const openId = state.session?.id;

	// Before the first paint: a later move of the focus would take it from a field somebody has already started typing in.
	useLayoutEffect(() => {
		document.title = `${tabTitle ?? title} · Tessyn`;
		heading.current?.focus();
		window.scrollTo(0, 0);
		return () => { document.title = 'Tessyn'; };
	}, [title, tabTitle]);

	return (
		<div className={wide ? 'site wide' : 'site'}>
			<header className="site-head">
				{signedIn
					? <a className="site-back" href={openId ? '#/s/' + encodeURIComponent(openId) : '#/'}>‹ Back to sessions</a>
					: <a className="site-brand" href="#/">Tessyn</a>}
			</header>
			<main className="site-main">
				<h1 ref={heading} tabIndex={-1}>{title}</h1>
				{children}
			</main>
			<footer className="site-foot">
				<nav aria-label="About">
					<a href="#/privacy">Privacy</a>
					<a href="#/terms">Terms</a>
					<a href={REPOSITORY_URL} target="_blank" rel="noopener noreferrer">GitHub</a>
					{site?.contactEmail && <ContactLink contact={site.contactEmail} label="Contact" />}
				</nav>
				<p>Tessyn is an independent project and not affiliated with Anthropic or OpenAI.</p>
			</footer>
		</div>
	);
}

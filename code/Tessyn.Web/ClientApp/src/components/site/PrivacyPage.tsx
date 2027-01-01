import { ContactLink } from './ContactLink';
import { Page } from './Page';
import { useSite } from './useSite';

/** The text is the agreed one, word for word; a sentence whose value the server does not have is left out. */
export function PrivacyPage() {
	const site = useSite();
	return (
		<Page title="Privacy">
			<div className="prose">
				<p>Tessyn Web connects your browser with the Tessyn app on your own PC. This page says what the server in between keeps, and what it doesn't.</p>
				<h2>What the server keeps</h2>
				<ul>
					<li><strong>Your account:</strong> your name, email address, password (only as a hash), the dates you registered, were approved and last signed in, and a hash of your desktop link token.</li>
					<li><strong>Notifications:</strong> if you switch them on, the address your browser's push service gave for this browser.</li>
					<li><strong>Technical logs:</strong> the web server logs each request with time, IP address, page and browser type for 14 days. Failed sign-ins are also logged with the IP address, until the system log is rotated (usually within a few months).</li>
				</ul>
				<h2>What passes through and isn't kept</h2>
				<ul>
					<li><strong>Your sessions:</strong> conversations, files and questions live on your PC. The server passes them on while you look at them. It holds recent updates in memory for up to 10 minutes, so that your phone can catch up after a short break, and doesn't write them to disk.</li>
					<li><strong>Uploads:</strong> a file you send from the browser waits on the server until your PC has fetched it, then it is deleted. A file that is never fetched is deleted within the hour.</li>
				</ul>
				<p>The connections between your browser, the server and your PC are encrypted (HTTPS). They are not end-to-end encrypted: the server could technically read what passes through it.</p>
				<h2>Who else is involved</h2>
				<ul>
					<li><strong>Hosting:</strong> the server is a rented machine at Contabo GmbH in Germany.</li>
					<li><strong>Email:</strong> confirmation and password emails are delivered through Brevo, an email service in France.</li>
					<li><strong>Notifications:</strong> they go through your browser maker's push service (Apple, Google, Mozilla or Microsoft). Their content is encrypted for your browser.</li>
				</ul>
				<h2>Cookies</h2>
				<p>Two cookies, both needed for signing in: one keeps you signed in, the other recognises a browser you have used for your account before. Your settings and unsent drafts are kept in your browser. There is no tracking, no advertising and no analytics.</p>
				<h2>Your choices</h2>
				<ul>
					<li><strong>Delete your account</strong> at any time under Account → Delete account. This removes your account data and notification addresses at once. The logs expire as described above.</li>
					{site?.contactEmail && <li><strong>Questions, or a copy of your data:</strong> <ContactLink contact={site.contactEmail} /></li>}
				</ul>
				{site?.operatorName && <p>Tessyn Web is operated by {site.operatorName}.</p>}
				<p className="hint">Last changed: 30 December 2026</p>
			</div>
		</Page>
	);
}

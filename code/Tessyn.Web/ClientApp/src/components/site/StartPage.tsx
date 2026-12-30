import { DOWNLOAD_URL } from './links';
import { Page } from './Page';
import { useSite } from './useSite';

export function StartPage() {
	const site = useSite();
	const closed = site?.registrationOpen === false;
	return (
		<Page title="Your Tessyn sessions, on your phone" tabTitle="Tessyn Web" wide>
			<p className="lead">Tessyn is a desktop app for Windows that runs your coding sessions on your own PC. Tessyn Web shows those sessions in the browser, wherever you are.</p>
			{closed && <p className="notice">Registration is closed at the moment.</p>}
			{site !== undefined && (
				<div className="site-actions">
					{!closed && <a className="btn primary" href="#/register">Create an account</a>}
					<a className={closed ? 'btn primary' : 'btn'} href="#/login">Sign in</a>
				</div>
			)}
			<ul className="features">
				<li><h2>Follow sessions live</h2><p>Read what a session is doing while it does it.</p></li>
				<li><h2>Answer and continue</h2><p>Answer its questions and give the next message.</p></li>
				<li><h2>Get a notification</h2><p>Your phone tells you when a session needs you.</p></li>
			</ul>
			<h2>How it works</h2>
			<ol className="steps">
				<li><strong>Register</strong> with your name and email address.</li>
				<li><strong>Get approved.</strong> Accounts are approved by hand. You'll get an email.</li>
				<li><strong>Connect your desktop</strong> with a link token you copy into Tessyn on your PC.</li>
			</ol>
			<p><a href={DOWNLOAD_URL} target="_blank" rel="noopener noreferrer">Get Tessyn for Windows</a></p>
		</Page>
	);
}

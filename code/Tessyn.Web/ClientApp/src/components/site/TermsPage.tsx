import { Page } from './Page';

/** The text is the agreed one, word for word. */
export function TermsPage() {
	return (
		<Page title="Terms">
			<div className="prose">
				<ul>
					<li><strong>What it is.</strong> Tessyn Web is a free extra for people who use the Tessyn desktop app. Accounts are approved by hand, and nobody is entitled to one.</li>
					<li><strong>What you bring.</strong> You need your own Tessyn installation and your own subscriptions, for example Claude or ChatGPT. The terms of those providers apply to you.</li>
					<li><strong>Keep your access safe.</strong> Whoever can sign in to your account can send messages to the sessions on your PC, and those sessions can run commands there. Use a password you use nowhere else, and keep the link token to yourself.</li>
					<li><strong>Fair use.</strong> Don't use the service for anything illegal, don't try to get into other people's accounts, and don't overload it.</li>
					<li><strong>No guarantee.</strong> The service is provided as it is, without warranty. It can change, pause or end. Your sessions stay on your PC.</li>
					<li><strong>Suspension.</strong> Accounts that break these rules can be suspended or deleted.</li>
					<li><strong>Independent project.</strong> Tessyn is not affiliated with, endorsed by or sponsored by Anthropic or OpenAI. Claude is a trademark of Anthropic. ChatGPT and Codex are trademarks of OpenAI.</li>
				</ul>
				<p className="hint">Last changed: 30 December 2026</p>
			</div>
		</Page>
	);
}

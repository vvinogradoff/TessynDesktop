import { useEffect, useState } from 'react';
import { Login } from './components/Login';
import { Main } from './components/Main';
import { AccountPage } from './components/site/AccountPage';
import { AdminPage } from './components/site/AdminPage';
import { ConnectPage } from './components/site/ConnectPage';
import { ForgotPage } from './components/site/ForgotPage';
import { PrivacyPage } from './components/site/PrivacyPage';
import { RegisterPage } from './components/site/RegisterPage';
import { SetPasswordPage } from './components/site/SetPasswordPage';
import { StartPage } from './components/site/StartPage';
import { TermsPage } from './components/site/TermsPage';
import { navigate, takeSetPasswordToken } from './lib/navigate';
import { isStandalone } from './lib/platform';
import { parseRoute, screenFor } from './lib/routes';
import { AppProvider, useApp } from './state/AppContext';

/** The current route, with the token of a mailed link already out of the address bar. */
function readRoute() {
	const token = takeSetPasswordToken();
	return { route: parseRoute(window.location.hash), token };
}

/** `linkNumber` counts the mailed links opened in this tab, so that each one starts on a fresh form. */
function useRoute() {
	const [current, setCurrent] = useState(readRoute);
	const [linkNumber, setLinkNumber] = useState(0);
	useEffect(() => {
		const onHash = () => {
			const route = parseRoute(window.location.hash);
			if (route.page === 'setPassword' && route.token) setLinkNumber((n) => n + 1);
			setCurrent(readRoute());
		};
		window.addEventListener('hashchange', onHash);
		return () => window.removeEventListener('hashchange', onHash);
	}, []);
	return { ...current, linkNumber };
}

function Gate() {
	const { state } = useApp();
	const { route, token, linkNumber } = useRoute();
	const screen = screenFor(route, { auth: state.auth, isAdmin: state.account?.isAdmin === true, standalone: isStandalone() });

	// A signed-in browser has no business on the sign-in or registration pages: the address says what is shown.
	const stray = screen === 'app' && route.page !== 'home' && route.page !== 'session';
	useEffect(() => { if (stray) navigate('', true); }, [stray]);

	switch (screen) {
		case 'splash': return <div className="splash">Tessyn</div>;
		case 'start': return <StartPage />;
		case 'login': return <Login />;
		case 'register': return <RegisterPage />;
		case 'forgot': return <ForgotPage />;
		case 'setPassword': return <SetPasswordPage key={linkNumber} token={token} />;
		case 'privacy': return <PrivacyPage />;
		case 'terms': return <TermsPage />;
		case 'account': return <AccountPage />;
		case 'admin': return <AdminPage />;
		case 'connect': return <ConnectPage />;
		case 'app': return <Main />;
	}
}

/** Re-renders every `intervalMs` so recency shading and relative times stay current. */
export function useTick(intervalMs: number): number {
	const [n, setN] = useState(0);
	useEffect(() => {
		const t = window.setInterval(() => setN((x) => x + 1), intervalMs);
		return () => window.clearInterval(t);
	}, [intervalMs]);
	return n;
}

export function App() {
	return <AppProvider><Gate /></AppProvider>;
}

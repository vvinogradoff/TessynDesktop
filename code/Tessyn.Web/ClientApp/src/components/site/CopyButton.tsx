import { useState } from 'react';

export function CopyButton({ text, what }: { text: string; what: string }) {
	const [done, setDone] = useState<'copied' | 'failed' | null>(null);
	const copy = () => {
		const written = navigator.clipboard ? navigator.clipboard.writeText(text) : Promise.reject(new Error('no clipboard'));
		written.then(() => setDone('copied'), () => setDone('failed'));
		window.setTimeout(() => setDone(null), 3000);
	};
	return (
		<button type="button" className="btn copy-btn" aria-label={'Copy ' + what} onClick={copy}>
			<span aria-live="polite">{done === 'copied' ? 'Copied' : done === 'failed' ? 'Select and copy' : 'Copy'}</span>
		</button>
	);
}

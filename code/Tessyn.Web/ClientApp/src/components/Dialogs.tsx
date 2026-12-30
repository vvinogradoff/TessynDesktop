import { useEffect, useRef, useState } from 'react';
import type { FormEvent, ReactNode } from 'react';
import { ActionButton } from './ActionButton';

export function Dialog({ title, children, onClose }: { title: string; children: ReactNode; onClose: () => void }) {
	const ref = useRef<HTMLDivElement>(null);
	// Keyboard users start inside the dialog and return to where they were (a child that takes the focus itself keeps it).
	useEffect(() => {
		const opener = document.activeElement as HTMLElement | null;
		if (!ref.current?.contains(opener)) ref.current?.focus();
		return () => opener?.focus?.({ preventScroll: true });
	}, []);
	useEffect(() => {
		const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape') onClose(); };
		window.addEventListener('keydown', onKey);
		return () => window.removeEventListener('keydown', onKey);
	}, [onClose]);
	return (
		<div className="backdrop" onClick={onClose}>
			<div ref={ref} tabIndex={-1} className="dialog" role="dialog" aria-label={title} onClick={(e) => e.stopPropagation()}>
				<h2>{title}</h2>
				{children}
			</div>
		</div>
	);
}

/** With `actionKey` the confirm button shows the delivery of its action (the caller closes the dialog when `onConfirm` resolves). */
export function ConfirmDialog(props: { title: string; message: string; confirmLabel: string; actionKey?: string; onConfirm: () => void | Promise<unknown>; onCancel: () => void }) {
	return (
		<Dialog title={props.title} onClose={props.onCancel}>
			<p>{props.message}</p>
			<div className="dialog-actions">
				<button type="button" className="btn" onClick={props.onCancel}>Cancel</button>
				{props.actionKey
					? <ActionButton actionKey={props.actionKey} label={props.confirmLabel} className="btn primary" onClick={() => void props.onConfirm()} />
					: <button type="button" className="btn primary" onClick={() => void props.onConfirm()}>{props.confirmLabel}</button>}
			</div>
		</Dialog>
	);
}

export function NameDialog(props: { title: string; label: string; confirmLabel: string; actionKey?: string; onSubmit: (name: string) => void | Promise<unknown>; onCancel: () => void }) {
	const [name, setName] = useState('');
	const ref = useRef<HTMLInputElement>(null);
	useEffect(() => { ref.current?.focus(); }, []);
	const submit = (e: FormEvent) => {
		e.preventDefault();
		if (name.trim()) void props.onSubmit(name.trim());
	};
	return (
		<Dialog title={props.title} onClose={props.onCancel}>
			<form onSubmit={submit}>
				<label className="field">{props.label}
					<input ref={ref} value={name} onChange={(e) => setName(e.target.value)} placeholder="Name" />
				</label>
				<div className="dialog-actions">
					<button type="button" className="btn" onClick={props.onCancel}>Cancel</button>
					{props.actionKey
						? <ActionButton type="submit" actionKey={props.actionKey} label={props.confirmLabel} className="btn primary" disabled={!name.trim()} />
						: <button type="submit" className="btn primary" disabled={!name.trim()}>{props.confirmLabel}</button>}
				</div>
			</form>
		</Dialog>
	);
}

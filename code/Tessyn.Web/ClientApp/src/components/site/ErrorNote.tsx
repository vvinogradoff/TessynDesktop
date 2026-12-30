export function ErrorNote({ text }: { text: string | null }) {
	return text ? <div className="form-error" role="alert">{text}</div> : null;
}

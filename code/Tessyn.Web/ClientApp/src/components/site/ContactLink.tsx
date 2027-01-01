/** The contact from the server's configuration: an address becomes a mail link, anything else is shown as it is. */
export function ContactLink({ contact, label }: { contact: string; label?: string }) {
	const href = /^https:\/\//i.test(contact) ? contact : /^[^\s@]+@[^\s@]+$/.test(contact) ? 'mailto:' + contact : null;
	return href ? <a href={href}>{label ?? contact}</a> : <span>{contact}</span>;
}

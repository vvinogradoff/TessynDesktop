import { existsSync, readdirSync, readFileSync } from 'node:fs';
import { join } from 'node:path';

// With Smtp:PickupDirectory the server writes its mails as .eml files instead of sending them; this reads them like a mail program.
const FOLDER = process.env.TESSYN_MAILS ?? '';
const DEADLINE_MS = 15_000;

export interface Mail { to: string; subject: string; body: string }

const lastRead = new Map<string, string>();

const unquote = (text: string) => Buffer.from(text.replace(/=\n/g, '').replace(/=([0-9A-F]{2})/gi, (_, hex: string) => String.fromCharCode(parseInt(hex, 16))), 'latin1');

const decodeWords = (header: string) => header
	.replace(/\?=\s+=\?/g, '?==?')
	.replace(/=\?utf-8\?([bq])\?(.*?)\?=/gi, (_, kind: string, data: string) =>
		(kind.toLowerCase() === 'b' ? Buffer.from(data, 'base64') : unquote(data.replace(/_/g, ' '))).toString('utf8'));

function parse(eml: string): Mail {
	const text = eml.replace(/\r\n/g, '\n');
	const split = text.indexOf('\n\n');
	const headers = new Map<string, string>();
	for (const line of text.slice(0, split).replace(/\n[ \t]+/g, ' ').split('\n')) {
		const colon = line.indexOf(':');
		headers.set(line.slice(0, colon).toLowerCase(), line.slice(colon + 1).trim());
	}
	const raw = text.slice(split + 2);
	const encoding = headers.get('content-transfer-encoding')?.toLowerCase();
	const body = encoding === 'base64' ? Buffer.from(raw, 'base64').toString('utf8') : encoding === 'quoted-printable' ? unquote(raw).toString('utf8') : raw;
	return { to: headers.get('to') ?? '', subject: decodeWords(headers.get('subject') ?? ''), body };
}

/** Only a file that reads the same twice is complete: the server may still be writing it. */
function completeMails(): Mail[] {
	if (!existsSync(FOLDER)) return [];
	return readdirSync(FOLDER).filter((f) => f.endsWith('.eml')).flatMap((file) => {
		let text = '';
		try { text = readFileSync(join(FOLDER, file), 'utf8'); } catch { /* still locked */ }
		const complete = text !== '' && lastRead.get(file) === text;
		lastRead.set(file, text);
		return complete ? [parse(text)] : [];
	});
}

export async function waitForMail(to: string, subject: string): Promise<Mail> {
	const until = Date.now() + DEADLINE_MS;
	for (;;) {
		const mails = completeMails();
		const found = mails.find((m) => m.to === to && m.subject === subject);
		if (found) return found;
		if (Date.now() > until) throw new Error(`No mail "${subject}" to ${to}; there are: ${mails.map((m) => `${m.to}: ${m.subject}`).join(' | ')}`);
		await new Promise((resolve) => setTimeout(resolve, 100));
	}
}

/** The link in the mail that opens the given page. */
export function linkTo(route: string, mail: Mail): string {
	const link = (mail.body.match(/https?:\/\/\S+/g) ?? []).find((url) => url.includes(route));
	if (!link) throw new Error(`No ${route} link in "${mail.subject}"`);
	return link;
}

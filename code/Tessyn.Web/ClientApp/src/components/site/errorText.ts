import { ApiError } from '../../api/rpc';

const waitText = (s: number) => s >= 7200 ? `${Math.ceil(s / 3600)} hours` : s >= 120 ? `${Math.ceil(s / 60)} minutes` : `${s} seconds`;

/** The sentence to show: the server's own; where it says how long a throttled call has to wait, "later" becomes that time. */
export function errorText(error: unknown): string {
	if (error instanceof ApiError && error.status === 429 && error.retryAfterSeconds) {
		const what = error.message.replace(/\.?\s*(Try again later)?\.?$/, '');
		return `${what}. Try again in ${waitText(error.retryAfterSeconds)}.`;
	}
	return error instanceof Error ? error.message : 'Something went wrong';
}

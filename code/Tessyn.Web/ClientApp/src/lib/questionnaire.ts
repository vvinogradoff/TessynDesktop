import type { AttentionQuestionAnswer, AttentionQuestionDto } from '../api/types';

/** Current value of one question: `value` for yesNo/single/text, `choices` for multi (FR.23.36 wire shape). */
export type QuestionValue = { value?: string; choices?: string[] };
export type QuestionValues = Record<number, QuestionValue>;

/** The persisted draft of one questionnaire card (FR.23.37): question values only, the note has its own reply draft. */
export interface QuestionnaireDraft {
	questions: AttentionQuestionAnswer[];
	/** Signature of the questions the answers belong to; drafts saved by older builds have none. */
	sig?: string;
}

const norm = (s: string | undefined) => (s ?? '').trim().toLowerCase();

export function choiceLetter(index: number): string {
	return String.fromCharCode(65 + index);
}

/** The recommendation of a question as a value (FR.23.35: every control starts there). */
export function recommendedValue(q: AttentionQuestionDto): QuestionValue {
	if (q.type === 'multi') return { choices: pickStored(q, q.recommendedChoices ?? []) };
	if (q.recommended === undefined || q.recommended === null) return {};
	if (q.type === 'single') return { value: pickStored(q, [q.recommended])[0] };
	if (q.type === 'yesNo') return { value: norm(q.recommended) === 'no' ? 'no' : 'yes' };
	return { value: q.recommended };
}

/** Choice labels from the question's own list, in its order, matched case-insensitively; unknown labels are dropped. */
function pickStored(q: AttentionQuestionDto, wanted: string[]): string[] {
	const set = new Set(wanted.map(norm));
	return q.choices.filter((c) => set.has(norm(c)));
}

export function recommendedValues(questions: AttentionQuestionDto[]): QuestionValues {
	const r: QuestionValues = {};
	for (const q of questions) r[q.number] = recommendedValue(q);
	return r;
}

export function hasRecommendation(q: AttentionQuestionDto): boolean {
	return q.type === 'multi' ? (q.recommendedChoices?.length ?? 0) > 0 || q.recommended !== undefined : q.recommended !== undefined && q.recommended !== null;
}

function sameValue(q: AttentionQuestionDto, a: QuestionValue, b: QuestionValue): boolean {
	if (q.type === 'multi') {
		const x = new Set((a.choices ?? []).map(norm));
		const y = new Set((b.choices ?? []).map(norm));
		return x.size === y.size && [...x].every((c) => y.has(c));
	}
	if (q.type === 'text') return (a.value ?? '').trim() === (b.value ?? '').trim();
	return norm(a.value) === norm(b.value);
}

/** True while the answer equals the recommendation (also when there is none and nothing is answered). */
export function isRecommended(q: AttentionQuestionDto, v: QuestionValue | undefined): boolean {
	return sameValue(q, v ?? {}, recommendedValue(q));
}

/** Reset shows only for a question with a recommendation whose answer differs from it (FR.23.35). */
export function canReset(q: AttentionQuestionDto, v: QuestionValue | undefined): boolean {
	return hasRecommendation(q) && !isRecommended(q, v);
}

export function isChoiceSelected(q: AttentionQuestionDto, v: QuestionValue | undefined, choice: string): boolean {
	if (q.type === 'multi') return (v?.choices ?? []).some((c) => norm(c) === norm(choice));
	return norm(v?.value) === norm(choice);
}

export function isChoiceRecommended(q: AttentionQuestionDto, choice: string): boolean {
	const r = recommendedValue(q);
	return q.type === 'multi' ? (r.choices ?? []).some((c) => norm(c) === norm(choice)) : r.value !== undefined && norm(r.value) === norm(choice);
}

/** Radio / toggle behaviour of FR.23.35. Single clears when the selected choice is clicked again; yes/no stays a radio. */
export function toggleChoice(q: AttentionQuestionDto, v: QuestionValue | undefined, choice: string): QuestionValue {
	if (q.type === 'multi') {
		const on = isChoiceSelected(q, v, choice);
		const next = on ? (v?.choices ?? []).filter((c) => norm(c) !== norm(choice)) : [...(v?.choices ?? []), choice];
		return { choices: q.choices.filter((c) => next.some((n) => norm(n) === norm(c))) };
	}
	if (q.type === 'single' && isChoiceSelected(q, v, choice)) return {};
	return { value: choice };
}

/** Wire answers for every question (FR.23.36): a missing value means no answer, empty choices means none selected. */
export function toAnswers(questions: AttentionQuestionDto[], values: QuestionValues): AttentionQuestionAnswer[] {
	return questions.map((q) => {
		const v = values[q.number] ?? {};
		if (q.type === 'multi') return { number: q.number, choices: [...(v.choices ?? [])] };
		const value = v.value;
		return value === undefined || (q.type === 'text' && value.trim() === '') ? { number: q.number } : { number: q.number, value };
	});
}

/** The daemon's draft as a stored one: null fields dropped, and a multi question without choices has none selected. */
export function fromDaemonDraft(questions: AttentionQuestionDto[], answers: AttentionQuestionAnswer[] | null | undefined): QuestionnaireDraft | null {
	if (!answers) return null;
	return {
		questions: answers.map((a) => {
			if (questions.find((q) => q.number === a.number)?.type === 'multi') return { number: a.number, choices: a.choices ?? [] };
			return a.value === undefined || a.value === null ? { number: a.number } : { number: a.number, value: a.value };
		}),
	};
}

/**
 * Restores values from a stored draft, or returns null when the draft no longer fits the questionnaire
 * (item re-posted with other questions, FR.23.37) so the card starts again from the recommendations.
 */
export function restoreValues(questions: AttentionQuestionDto[], draft: QuestionnaireDraft | null | undefined): QuestionValues | null {
	const list = draft?.questions;
	if (!Array.isArray(list) || list.length !== questions.length) return null;
	const values: QuestionValues = {};
	for (const q of questions) {
		const a = list.find((x) => x && x.number === q.number);
		if (!a) return null;
		if (q.type === 'multi') {
			if (a.value !== undefined || !Array.isArray(a.choices)) return null;
			const stored = pickStored(q, a.choices);
			if (stored.length !== a.choices.length) return null;
			values[q.number] = { choices: stored };
		} else if (a.value === undefined) {
			if (a.choices !== undefined) return null;
			values[q.number] = {};
		} else if (typeof a.value !== 'string' || a.choices !== undefined) {
			return null;
		} else if (q.type === 'text') {
			values[q.number] = { value: a.value };
		} else if (q.type === 'yesNo') {
			if (norm(a.value) !== 'yes' && norm(a.value) !== 'no') return null;
			values[q.number] = { value: norm(a.value) };
		} else {
			const stored = pickStored(q, [a.value]);
			if (stored.length !== 1) return null;
			values[q.number] = { value: stored[0] };
		}
	}
	return values;
}

// "I'm ready to send answers" (FR.23.45): a questionnaire card could be sent untouched, so the User confirms each one.

export const READY_LABEL = "I'm ready to send answers";
export const NOT_READY_TOOLTIP = `Tick "${READY_LABEL}" first`;

/** The ticked cards: item id to the signature of the questions that were on screen when the User ticked. */
export type ReadyTicks = Record<string, string>;

type Card = { id: string; questions?: AttentionQuestionDto[] };

export const needsReadyTick = (item: Card) => (item.questions?.length ?? 0) > 0;

/** Identifies the questions of a card: a re-post with other questions has another signature. */
export const signature = (item: Card) => JSON.stringify(item.questions ?? []);

export const isTicked = (ticks: ReadyTicks, item: Card) => ticks[item.id] === signature(item);

export function setTick(ticks: ReadyTicks, item: Card, on: boolean): ReadyTicks {
	const { [item.id]: _old, ...rest } = ticks;
	return on ? { ...rest, [item.id]: signature(item) } : rest;
}

/** Drops the ticks of items re-posted with other questions or gone, so that a later re-post cannot revive one. */
export function pruneTicks(ticks: ReadyTicks, items: Card[]): ReadyTicks {
	const kept = Object.entries(ticks).filter(([id, sig]) => items.some((i) => i.id === id && signature(i) === sig));
	return kept.length === Object.keys(ticks).length ? ticks : Object.fromEntries(kept);
}

/** Reply and Ctrl+Enter: a questionnaire card needs the tick, any other card needs text. */
export function canReplyCard(ticks: ReadyTicks, item: Card, text: string): boolean {
	return needsReadyTick(item) ? isTicked(ticks, item) : !!text.trim();
}

/** The cards "Send answers (n)" counts and sends (FR.23.21). */
export function sendableCards<T extends Card>(ticks: ReadyTicks, items: T[], textOf: (id: string) => string): T[] {
	return items.filter((i) => canReplyCard(ticks, i, textOf(i.id)));
}

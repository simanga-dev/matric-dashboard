/** Presentation metadata for the past-papers library. */

import type {
	PastPaper,
	PastPaperKind,
	PastPaperLanguage,
	PastPaperSession
} from '$lib/types/past-papers';

export type SubjectCategory =
	| 'mathematics'
	| 'sciences'
	| 'languages'
	| 'humanities'
	| 'commerce'
	| 'technology';

interface CategoryStyle {
	label: string;
	badgeClass: string;
	dotClass: string;
}

export const categoryStyles: Record<SubjectCategory, CategoryStyle> = {
	mathematics: {
		label: 'Maths',
		badgeClass: 'bg-emerald-600 text-white',
		dotClass: 'bg-emerald-600'
	},
	sciences: {
		label: 'Science',
		badgeClass: 'bg-sky-600 text-white',
		dotClass: 'bg-sky-600'
	},
	languages: {
		label: 'Language',
		badgeClass: 'bg-rose-500 text-white',
		dotClass: 'bg-rose-500'
	},
	humanities: {
		label: 'Humanities',
		badgeClass: 'bg-violet-500 text-white',
		dotClass: 'bg-violet-500'
	},
	commerce: {
		label: 'Commerce',
		badgeClass: 'bg-amber-500 text-amber-950',
		dotClass: 'bg-amber-500'
	},
	technology: {
		label: 'Tech',
		badgeClass: 'bg-cyan-600 text-white',
		dotClass: 'bg-cyan-600'
	}
};

export function subjectCategory(subject: string): SubjectCategory {
	if (/^(mathematics|mathematical literacy|technical mathematics)/i.test(subject)) {
		return 'mathematics';
	}
	if (/(physical|life|agricultural|technical|marine) sciences/i.test(subject)) return 'sciences';
	if (/(accounting|business studies|economics|consumer studies)/i.test(subject)) return 'commerce';
	if (
		/(information technology|computer applications?|engineering graphic|design|technology)/i.test(
			subject
		)
	) {
		return 'technology';
	}
	if (
		/(english|afrikaans|isi|sesotho|setswana|sepedi|siswati|tshivenda|xitsonga|sign language)/i.test(
			subject
		)
	) {
		return 'languages';
	}
	// Geography, history, tourism and anything unfamiliar share the neutral
	// humanities treatment rather than a random hue.
	return 'humanities';
}

export const sessionLabels: Record<PastPaperSession, string> = {
	November: 'November',
	MayJune: 'May/June',
	FebMarch: 'Feb/March',
	Exemplar: 'Exemplar',
	CommonPaper: 'Common Paper'
};

export const kindLabels: Record<PastPaperKind, string> = {
	QuestionPaper: 'Question paper',
	Memo: 'Memo',
	AnswerBook: 'Answer book',
	Addendum: 'Addendum',
	Other: 'Other document'
};

export const languageLabels: Record<PastPaperLanguage, string> = {
	English: 'English',
	Afrikaans: 'Afrikaans',
	EnglishAndAfrikaans: 'English & Afrikaans'
};

/** Short label for which paper this is, e.g. "Paper 1 (Woodworking)". */
export function paperLabel(paper: Pick<PastPaper, 'paperNumber' | 'variant'>): string {
	const base = paper.paperNumber === null ? '' : `Paper ${paper.paperNumber}`;
	if (!paper.variant) return base || 'Paper';
	return base ? `${base} (${paper.variant})` : paper.variant;
}

/** Human readable file size, e.g. "512 KB" or "1.3 MB". */
export function formatFileSize(bytes: number): string {
	if (bytes < 1024) return `${bytes} B`;
	if (bytes < 1024 * 1024) return `${Math.round(bytes / 1024)} KB`;
	return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
}

/** Whether the browser can show the file inline instead of downloading it. */
export function isPreviewable(paper: Pick<PastPaper, 'fileType'>): boolean {
	return paper.fileType.toLowerCase() === 'pdf';
}

/** A run of snippet text, flagged when it is a search match. */
export interface SnippetSegment {
	text: string;
	match: boolean;
}

/**
 * Splits a search snippet into plain and matched runs. The API wraps matched
 * words in `<<` and `>>`; the result is rendered as text, never as HTML.
 */
export function parseSnippet(snippet: string): SnippetSegment[] {
	const segments: SnippetSegment[] = [];
	const pattern = /<<(.*?)>>/gs;
	let last = 0;
	for (const found of snippet.matchAll(pattern)) {
		const start = found.index;
		if (start > last) segments.push({ text: snippet.slice(last, start), match: false });
		const matched = found[1] ?? '';
		if (matched) segments.push({ text: matched, match: true });
		last = start + found[0].length;
	}
	if (last < snippet.length) segments.push({ text: snippet.slice(last), match: false });
	return segments;
}

/** A run of answer text, or a reference to citation `[index]`. */
export type AnswerSegment = { kind: 'text'; text: string } | { kind: 'cite'; index: number };

/**
 * Splits a generated answer into text and `[n]` citation markers. Markers
 * whose number is not in `known` stay as plain text so a hallucinated
 * reference never renders as a link.
 */
export function parseAnswer(answer: string, known: ReadonlySet<number>): AnswerSegment[] {
	const segments: AnswerSegment[] = [];
	const pattern = /\[(\d{1,3})\]/g;
	let buffer = '';
	let last = 0;
	for (const found of answer.matchAll(pattern)) {
		const index = Number(found[1]);
		buffer += answer.slice(last, found.index);
		last = found.index + found[0].length;
		if (known.has(index)) {
			if (buffer) segments.push({ kind: 'text', text: buffer });
			buffer = '';
			segments.push({ kind: 'cite', index });
		} else {
			buffer += found[0];
		}
	}
	buffer += answer.slice(last);
	if (buffer) segments.push({ kind: 'text', text: buffer });
	return segments;
}

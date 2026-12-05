/** Client-side rules for uploading a past paper. The backend re-checks every rule. */

import type { PastPaperSession } from '$lib/types/past-papers';

/**
 * Canonical subject names an upload may target.
 * Mirrors backend `PastPaperKeyParser.Subjects` (PastPaperKeyParser.cs) - keep the two lists in sync.
 */
export const PAST_PAPER_SUBJECTS = [
	'Accounting',
	'Afrikaans',
	'Agricultural Management Practices',
	'Agricultural Sciences',
	'Agricultural Technology',
	'Business Studies',
	'Civil Technology',
	'Computer Applications Technology',
	'Consumer Studies',
	'Dance Studies',
	'Design',
	'Dramatic Arts',
	'Economics',
	'Electrical Technology',
	'Engineering Graphics and Design',
	'English',
	'Geography',
	'History',
	'Hospitality Studies',
	'Information Technology',
	'IsiNdebele',
	'IsiXhosa',
	'IsiZulu',
	'Life Orientation',
	'Life Sciences',
	'Marine Sciences',
	'Mathematical Literacy',
	'Mathematics',
	'Mechanical Technology',
	'Music',
	'Physical Sciences',
	'Religion Studies',
	'Sepedi',
	'Sesotho',
	'Setswana',
	'Siswati',
	'South African Sign Language',
	'Technical Mathematics',
	'Technical Sciences',
	'Tourism',
	'Tshivenda',
	'Visual Arts',
	'Xitsonga'
] as const;

/** Examination sittings an upload may target, in display order. */
export const PAST_PAPER_SESSIONS: readonly PastPaperSession[] = [
	'November',
	'MayJune',
	'FebMarch',
	'Exemplar',
	'CommonPaper'
];

/** Maximum PDF size in bytes (50 MB). Mirrors backend `PastPaperUploadRules.MaxFileSizeBytes`. */
export const MAX_PAST_PAPER_BYTES = 50 * 1024 * 1024;

/** Maximum display title length. Mirrors backend `PastPaperUploadRules.MaxFileNameLength`. */
export const MAX_PAST_PAPER_TITLE_LENGTH = 150;

/** Earliest accepted year. Mirrors backend `PastPaperUploadRules.MinYear`. */
export const MIN_PAST_PAPER_YEAR = 2000;

/** Why a chosen file cannot be uploaded. */
export type PdfFileProblem = 'notPdf' | 'empty' | 'tooLarge';

/** Checks the extension and size of a chosen file. Returns null when the file is acceptable. */
export function checkPdfFile(file: Pick<File, 'name' | 'size'>): PdfFileProblem | null {
	if (!file.name.toLowerCase().endsWith('.pdf')) return 'notPdf';
	if (file.size === 0) return 'empty';
	if (file.size > MAX_PAST_PAPER_BYTES) return 'tooLarge';
	return null;
}

/** Display title suggested for a file: its name without directories or the `.pdf` extension. */
export function titleFromFileName(fileName: string): string {
	const base = fileName.split(/[\\/]/).pop() ?? '';
	return base
		.replace(/\.pdf$/i, '')
		.trim()
		.slice(0, MAX_PAST_PAPER_TITLE_LENGTH);
}

/** Selectable upload years, newest first: next year down to {@link MIN_PAST_PAPER_YEAR}. */
export function uploadYears(now: Date): number[] {
	const years: number[] = [];
	for (let year = now.getUTCFullYear() + 1; year >= MIN_PAST_PAPER_YEAR; year--) {
		years.push(year);
	}
	return years;
}

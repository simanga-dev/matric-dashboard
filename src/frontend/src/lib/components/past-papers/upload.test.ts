import { describe, expect, it } from 'vitest';
import {
	MAX_PAST_PAPER_BYTES,
	MAX_PAST_PAPER_TITLE_LENGTH,
	PAST_PAPER_SUBJECTS,
	checkPdfFile,
	titleFromFileName,
	uploadYears
} from './upload';

describe('checkPdfFile', () => {
	it('accepts a PDF within the size limit, whatever the extension casing', () => {
		expect(checkPdfFile({ name: 'paper.pdf', size: 1024 })).toBeNull();
		expect(checkPdfFile({ name: 'PAPER.PDF', size: MAX_PAST_PAPER_BYTES })).toBeNull();
	});

	it('rejects files without a .pdf extension', () => {
		expect(checkPdfFile({ name: 'paper.docx', size: 1024 })).toBe('notPdf');
		expect(checkPdfFile({ name: 'paper.pdf.exe', size: 1024 })).toBe('notPdf');
	});

	it('rejects empty and oversized files', () => {
		expect(checkPdfFile({ name: 'paper.pdf', size: 0 })).toBe('empty');
		expect(checkPdfFile({ name: 'paper.pdf', size: MAX_PAST_PAPER_BYTES + 1 })).toBe('tooLarge');
	});
});

describe('titleFromFileName', () => {
	it('drops the extension and any client path', () => {
		expect(titleFromFileName('Mathematics P1 Nov 2025.pdf')).toBe('Mathematics P1 Nov 2025');
		expect(titleFromFileName('C:\\fakepath\\History P2.PDF')).toBe('History P2');
	});

	it('truncates to the backend title limit', () => {
		expect(titleFromFileName(`${'a'.repeat(200)}.pdf`)).toHaveLength(MAX_PAST_PAPER_TITLE_LENGTH);
	});
});

describe('uploadYears', () => {
	it('lists next year down to 2000', () => {
		const years = uploadYears(new Date(Date.UTC(2026, 5, 1)));
		expect(years[0]).toBe(2027);
		expect(years.at(-1)).toBe(2000);
		expect(years).toHaveLength(28);
	});
});

describe('PAST_PAPER_SUBJECTS', () => {
	it('is sorted and unique like the backend canonical list', () => {
		expect(new Set(PAST_PAPER_SUBJECTS).size).toBe(PAST_PAPER_SUBJECTS.length);
		expect([...PAST_PAPER_SUBJECTS]).toEqual([...PAST_PAPER_SUBJECTS].toSorted());
		expect(PAST_PAPER_SUBJECTS).toHaveLength(43);
	});
});

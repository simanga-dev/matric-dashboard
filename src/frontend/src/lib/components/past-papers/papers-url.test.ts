import { describe, expect, it } from 'vitest';
import {
	hasActiveFilters,
	isContentSearch,
	parsePastPaperFilters,
	pastPapersHref,
	toPastPaperQuery,
	toPastPaperSearchQuery
} from './papers-url';

const parse = (query: string) => parsePastPaperFilters(new URLSearchParams(query));

describe('past paper URL state', () => {
	it('defaults to content mode and browses question papers, newest first, page 1', () => {
		const filters = parse('');
		expect(filters.mode).toBe('content');
		expect(isContentSearch(filters)).toBe(false);
		expect(filters.kind).toBe('QuestionPaper');
		expect(filters.sort).toBe('newest');
		expect(filters.page).toBe(1);
		expect(hasActiveFilters(filters)).toBe(false);
		expect(pastPapersHref(filters)).toBe('/past-papers');
	});

	it('reads valid filters from the query string', () => {
		const filters = parse(
			'search=algebra&subject=Mathematics&year=2024&session=MayJune&grade=12&language=English&paper=2&kind=Memo&sort=oldest&page=3'
		);
		expect(filters).toEqual({
			search: 'algebra',
			mode: 'content',
			subject: 'Mathematics',
			year: 2024,
			session: 'MayJune',
			grade: 12,
			language: 'English',
			paperNumber: 2,
			kind: 'Memo',
			sort: 'oldest',
			page: 3
		});
		expect(hasActiveFilters(filters)).toBe(true);
	});

	it('drops values the API would reject', () => {
		const filters = parse('year=1999&session=Winter&grade=9&paper=7&kind=Poster&sort=x&page=0');
		expect(filters.year).toBeNull();
		expect(filters.session).toBeNull();
		expect(filters.grade).toBeNull();
		expect(filters.paperNumber).toBeNull();
		expect(filters.kind).toBe('QuestionPaper');
		expect(filters.sort).toBe('newest');
		expect(filters.page).toBe(1);
	});

	it('treats kind=all as every document type', () => {
		const filters = parse('kind=all');
		expect(filters.kind).toBeNull();
		expect(toPastPaperQuery(filters).kind).toBeUndefined();
		expect(pastPapersHref(filters)).toBe('/past-papers?kind=all');
	});

	it('round-trips filters through the href', () => {
		const filters = parse('subject=Physical Sciences&year=2023&paper=1&page=2');
		const href = pastPapersHref(filters);
		expect(parse(href.split('?')[1] ?? '')).toEqual(filters);
	});

	it('maps filters to the list query with a fixed page size', () => {
		expect(toPastPaperQuery(parse('subject=Accounting&page=2'))).toEqual({
			search: undefined,
			subject: 'Accounting',
			year: undefined,
			session: undefined,
			grade: undefined,
			language: undefined,
			paperNumber: undefined,
			kind: 'QuestionPaper',
			sort: 'newest',
			pageNumber: 2,
			pageSize: 48
		});
	});

	it('accepts explicit content mode and omits it from the href', () => {
		const filters = parse('search=photosynthesis&mode=content');
		expect(filters.mode).toBe('content');
		expect(isContentSearch(filters)).toBe(true);
		expect(pastPapersHref(filters)).toBe('/past-papers?search=photosynthesis');
	});

	it('preserves explicit title mode in the href', () => {
		const filters = parse('search=mathematics&mode=title');
		expect(filters.mode).toBe('title');
		expect(isContentSearch(filters)).toBe(false);
		expect(pastPapersHref(filters)).toBe('/past-papers?search=mathematics&mode=title');
	});

	it('falls back to content mode for unknown modes', () => {
		expect(parse('mode=semantic').mode).toBe('content');
	});

	it('allows longer search text in content mode', () => {
		const long = 'a'.repeat(250);
		expect(parse(`search=${long}&mode=title`).search).toHaveLength(100);
		expect(parse(`search=${long}`).search).toHaveLength(200);
	});

	it('requires a two-character query before searching content', () => {
		expect(isContentSearch(parse('search=a&mode=content'))).toBe(false);
		expect(isContentSearch(parse('search=ab'))).toBe(true);
	});

	it('maps filters to the content search query', () => {
		expect(toPastPaperSearchQuery(parse('search=newton&mode=content&year=2024&page=3'))).toEqual({
			q: 'newton',
			subject: undefined,
			year: 2024,
			session: undefined,
			grade: undefined,
			language: undefined,
			paperNumber: undefined,
			kind: 'QuestionPaper',
			pageNumber: 3,
			pageSize: 20
		});
	});
});

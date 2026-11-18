import { describe, expect, it } from 'vitest';
import type { SchoolSubject, SchoolSubjects } from '$lib/types/dashboard';
import { previousSubjectYear, subjectComparisonRows } from './school-subject-comparison';

function subject(code: string, name: string, percentAchieved: number | null): SchoolSubject {
	return { subjectId: code, code, name, totalWrote: 40, achieved: null, percentAchieved };
}

function results(year: number, subjects: SchoolSubject[]): SchoolSubjects {
	return { schoolId: '100', year, availableYears: [2022, 2023, 2024], subjects };
}

describe('previous subject year', () => {
	it('picks the most recent year before the latest', () => {
		expect(previousSubjectYear([2020, 2024, 2022], 2024)).toBe(2022);
	});

	it('is null when the latest year is the only one', () => {
		expect(previousSubjectYear([2024], 2024)).toBeNull();
		expect(previousSubjectYear([], 2024)).toBeNull();
	});
});

describe('subject comparison rows', () => {
	it('joins previous results by code and marks subjects new to the latest year', () => {
		const rows = subjectComparisonRows(
			{
				latest: results(2024, [
					subject('MATH', 'Mathematics', 68),
					subject('CAT', 'Computer Applications Technology', 90),
					subject('HIST', 'History', null)
				]),
				previous: results(2023, [
					subject('MATH', 'Mathematics', 61.5),
					subject('HIST', 'History', 55),
					subject('GEO', 'Geography', 70)
				])
			},
			(code) => `/subjects/${code}`
		);

		expect(rows).toEqual([
			{ key: 'MATH', label: 'Mathematics', a: 61.5, b: 68, href: '/subjects/MATH' },
			{
				key: 'CAT',
				label: 'Computer Applications Technology',
				a: null,
				b: 90,
				note: 'new',
				href: '/subjects/CAT'
			},
			{ key: 'HIST', label: 'History', a: 55, b: null, href: '/subjects/HIST' }
		]);
	});

	it('leaves rows unmarked and unlinked without a previous year or link builder', () => {
		const rows = subjectComparisonRows({
			latest: results(2024, [subject('MATH', 'Mathematics', 68)]),
			previous: null
		});

		expect(rows).toEqual([{ key: 'MATH', label: 'Mathematics', a: null, b: 68 }]);
	});
});

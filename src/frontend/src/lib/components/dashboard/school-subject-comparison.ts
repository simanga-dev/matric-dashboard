/**
 * Builds the year-on-year subject comparison for a school: which earlier
 * year to compare against, and the dumbbell rows joined by subject code.
 */

import type { SchoolSubjects } from '$lib/types/dashboard';
import type { DumbbellRow } from './dumbbell-chart';

/** A school's subject results for its latest year and, when available, the year before. */
export interface SchoolSubjectYears {
	latest: SchoolSubjects;
	previous: SchoolSubjects | null;
}

/** The most recent year with subject data before `latestYear`, or null when there is none. */
export function previousSubjectYear(availableYears: number[], latestYear: number): number | null {
	const earlier = availableYears.filter((year) => year < latestYear);
	return earlier.length > 0 ? Math.max(...earlier) : null;
}

/**
 * One row per subject written in the latest year, with the previous year's
 * pass percentage joined by subject code. Subjects not written in the
 * previous year are marked "new" when a previous year exists.
 */
export function subjectComparisonRows(
	years: SchoolSubjectYears,
	hrefFor?: (code: string) => string
): DumbbellRow[] {
	const previousByCode = new Map(
		(years.previous?.subjects ?? []).map((subject) => [subject.code, subject])
	);
	return years.latest.subjects.map((subject) => {
		const previous = previousByCode.get(subject.code);
		const row: DumbbellRow = {
			key: subject.code,
			label: subject.name,
			a: previous?.percentAchieved ?? null,
			b: subject.percentAchieved
		};
		if (years.previous && !previous) row.note = 'new';
		if (hrefFor) row.href = hrefFor(subject.code);
		return row;
	});
}

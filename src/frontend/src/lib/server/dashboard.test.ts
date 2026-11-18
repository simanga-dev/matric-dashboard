import { describe, expect, it, vi } from 'vitest';
import type { SchoolSubjects } from '$lib/types/dashboard';
import { getSchoolSubjectYears } from './dashboard';

const origin = 'http://frontend.test';

function subjects(year: number | null, availableYears: number[]): SchoolSubjects {
	return { schoolId: '100', year, availableYears, subjects: [] };
}

/** Routes subject requests by their `year` query; `latest` answers requests without one. */
function transport(responses: Record<string, Response>) {
	return vi.fn<typeof fetch>(async (input) => {
		const url = new URL(input instanceof Request ? input.url : String(input));
		return (
			responses[url.searchParams.get('year') ?? 'latest'] ?? new Response(null, { status: 500 })
		);
	});
}

describe('school subject years', () => {
	it('loads the latest year and the previous year with data', async () => {
		const latest = subjects(2024, [2021, 2023, 2024]);
		const previous = subjects(2023, [2021, 2023, 2024]);
		const fetch = transport({ latest: Response.json(latest), '2023': Response.json(previous) });

		expect(await getSchoolSubjectYears(fetch, origin, '100')).toEqual({ latest, previous });
		expect(fetch).toHaveBeenCalledTimes(2);
	});

	it('skips the previous-year request when only one year exists', async () => {
		const latest = subjects(2024, [2024]);
		const fetch = transport({ latest: Response.json(latest) });

		expect(await getSchoolSubjectYears(fetch, origin, '100')).toEqual({ latest, previous: null });
		expect(fetch).toHaveBeenCalledTimes(1);
	});

	it('keeps schools without subject data distinct from failed reads', async () => {
		const latest = subjects(null, []);
		const fetch = transport({ latest: Response.json(latest) });

		expect(await getSchoolSubjectYears(fetch, origin, '100')).toEqual({ latest, previous: null });
	});

	it('drops only the comparison when the previous year fails', async () => {
		const latest = subjects(2024, [2023, 2024]);
		const fetch = transport({ latest: Response.json(latest) });

		expect(await getSchoolSubjectYears(fetch, origin, '100')).toEqual({ latest, previous: null });
	});

	it('returns null when the latest year cannot be read', async () => {
		const fetch = vi.fn<typeof globalThis.fetch>().mockRejectedValue(new TypeError('network down'));

		expect(await getSchoolSubjectYears(fetch, origin, '100')).toBeNull();
	});
});

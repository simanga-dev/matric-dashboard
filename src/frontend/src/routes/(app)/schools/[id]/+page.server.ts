import type { PageServerLoad } from './$types';
import { getSchoolById, getSchoolSpatial, getSchoolSubjectYears } from '$lib/server/dashboard';

export const load: PageServerLoad = async ({ fetch, url, params }) => {
	const [school, spatial, subjectYears] = await Promise.all([
		getSchoolById(fetch, url.origin, params.id),
		getSchoolSpatial(fetch, url.origin, params.id),
		getSchoolSubjectYears(fetch, url.origin, params.id)
	]);
	return { school, spatial, subjectYears };
};

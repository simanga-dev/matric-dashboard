import { createApiClient } from '$lib/api/client';
import {
	fetchPastPaperFacets,
	fetchPastPapers,
	searchPastPaperContent
} from '$lib/api/past-papers';
import {
	isContentSearch,
	parsePastPaperFilters,
	toPastPaperQuery,
	toPastPaperSearchQuery
} from '$lib/components/past-papers/papers-url';
import type { PastPaperFacets, PastPaperList, PastPaperSearchList } from '$lib/types/past-papers';
import type { PageLoad } from './$types';

/**
 * Loads the filter options plus either one page of past papers or, when the
 * search box is in "inside papers" mode, one page of content search results.
 * Query changes rerun this load, so the URL drives the view. Failures render
 * an in-page retry instead of an error page.
 */
export const load: PageLoad = async ({ fetch, url }) => {
	const filters = parsePastPaperFilters(url.searchParams);
	const client = createApiClient(fetch, url.origin);
	const contentSearch = isContentSearch(filters);

	const [list, facets] = await Promise.allSettled([
		contentSearch
			? searchPastPaperContent(toPastPaperSearchQuery(filters), client)
			: fetchPastPapers(toPastPaperQuery(filters), client),
		fetchPastPaperFacets(client)
	]);

	const options: PastPaperFacets | null = facets.status === 'fulfilled' ? facets.value : null;
	const value = list.status === 'fulfilled' ? list.value : null;
	const papers: PastPaperList | null = !contentSearch && value ? (value as PastPaperList) : null;
	const results: PastPaperSearchList | null =
		contentSearch && value ? (value as PastPaperSearchList) : null;

	return {
		filters,
		papers,
		results,
		facets: options,
		loadError: value
			? null
			: contentSearch
				? 'Failed to search inside past papers'
				: 'Failed to load past papers'
	};
};

import type {
	AskPastPapersInput,
	PastPaperAnswer,
	PastPaperFacets,
	PastPaperList,
	PastPaperQuery,
	PastPaperSearchList,
	PastPaperSearchQuery
} from '$lib/types/past-papers';
import type { components } from './v1';

type GetResponse<T> = {
	200: { content: { 'application/json': T } };
	default: { content: { 'application/problem+json': components['schemas']['ProblemDetails'] } };
};

/** Past paper contracts supplement the generated spec until it includes these endpoints. */
export interface PastPaperPaths {
	'/api/v1/past-papers': {
		get: {
			parameters: { query?: PastPaperQuery };
			responses: GetResponse<PastPaperList>;
		};
	};
	'/api/v1/past-papers/facets': {
		get: { responses: GetResponse<PastPaperFacets> };
	};
	'/api/v1/past-papers/search': {
		get: {
			parameters: { query: PastPaperSearchQuery };
			responses: GetResponse<PastPaperSearchList>;
		};
	};
	'/api/v1/past-papers/ask': {
		post: {
			requestBody: { content: { 'application/json': AskPastPapersInput } };
			responses: GetResponse<PastPaperAnswer>;
		};
	};
}

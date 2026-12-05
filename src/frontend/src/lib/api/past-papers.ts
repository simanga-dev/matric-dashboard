import { browserClient } from './client';
import type {
	AskPastPapersInput,
	PastPaper,
	PastPaperAnswer,
	PastPaperFacets,
	PastPaperSearchList,
	PastPaperSearchQuery,
	PastPaperList,
	PastPaperQuery,
	PastPaperSession
} from '$lib/types/past-papers';

type ApiClient = typeof browserClient;

/** Fetches one page of past papers matching the query. */
export async function fetchPastPapers(
	query: PastPaperQuery = {},
	client: ApiClient = browserClient
): Promise<PastPaperList> {
	const { data, error } = await client.GET('/api/v1/past-papers', { params: { query } });
	if (error || !data) throw new Error('Failed to fetch past papers');
	return data;
}

/** Fetches the subjects, years, sessions and languages available for filtering. */
export async function fetchPastPaperFacets(
	client: ApiClient = browserClient
): Promise<PastPaperFacets> {
	const { data, error } = await client.GET('/api/v1/past-papers/facets');
	if (error || !data) throw new Error('Failed to fetch past paper filters');
	return data;
}

/** Fetches one page of papers whose text matches the query. */
export async function searchPastPaperContent(
	query: PastPaperSearchQuery,
	client: ApiClient = browserClient
): Promise<PastPaperSearchList> {
	const { data, error } = await client.GET('/api/v1/past-papers/search', { params: { query } });
	if (error || !data) throw new Error('Failed to search past papers');
	return data;
}

/** Why an ask request failed, so the UI can show a specific message. */
export type AskPastPapersFailure =
	| 'forbidden'
	| 'unauthorized'
	| 'rateLimited'
	| 'unavailable'
	| 'invalid'
	| 'failed';

/** Outcome of {@link askPastPapers}. */
export type AskPastPapersResult =
	| { ok: true; answer: PastPaperAnswer }
	| { ok: false; reason: AskPastPapersFailure };

/** Asks a question answered from past paper content. Requires a signed-in user. */
export async function askPastPapers(
	input: AskPastPapersInput,
	client: ApiClient = browserClient
): Promise<AskPastPapersResult> {
	try {
		const { data, response } = await client.POST('/api/v1/past-papers/ask', { body: input });
		if (data) return { ok: true, answer: data };
		return { ok: false, reason: askFailureReason(response.status) };
	} catch {
		return { ok: false, reason: 'failed' };
	}
}

function askFailureReason(status: number): AskPastPapersFailure {
	switch (status) {
		case 400:
			return 'invalid';
		case 401:
			return 'unauthorized';
		case 403:
			return 'forbidden';
		case 429:
			return 'rateLimited';
		case 503:
			return 'unavailable';
		default:
			return 'failed';
	}
}

/**
 * URL of a past paper file. `download` asks the API for an attachment
 * instead of inline display.
 */
export function pastPaperFileUrl(id: string, download = false): string {
	const path = `/api/v1/past-papers/${encodeURIComponent(id)}/file`;
	return download ? `${path}?download=true` : path;
}

/** Form fields for {@link uploadPastPaper}. */
export interface UploadPastPaperFields {
	/** The PDF file (at most 50 MB). */
	file: File;
	/** A canonical subject name, e.g. "Mathematics". */
	subject: string;
	year: number;
	session: PastPaperSession;
	/** Optional display title without extension. Defaults server-side to the file's name. */
	fileName?: string;
}

/** Outcome of {@link uploadPastPaper}. On failure `error` holds the parsed ProblemDetails body, if any. */
export type UploadPastPaperResult =
	| { ok: true; paper: PastPaper }
	| { ok: false; response: Response; error: unknown };

const UPLOAD_PATH = '/api/v1/past-papers';
const REFRESH_PATH = '/api/auth/refresh';

/** Builds the multipart body. Field names match the backend `UploadPastPaperRequest`. */
function buildUploadForm(fields: UploadPastPaperFields): FormData {
	const form = new FormData();
	form.append('File', fields.file, fields.file.name);
	form.append('Subject', fields.subject);
	form.append('Year', String(fields.year));
	form.append('Session', fields.session);
	const fileName = fields.fileName?.trim();
	if (fileName) form.append('FileName', fileName);
	return form;
}

async function readJson(response: Response): Promise<unknown> {
	try {
		return await response.json();
	} catch {
		return undefined;
	}
}

/**
 * Uploads a PDF past paper through the same-origin API proxy.
 *
 * Uses native `fetch` with `FormData` because openapi-fetch breaks multipart
 * bodies. The browser sets the multipart boundary and the Origin header the
 * proxy's CSRF check relies on. As `browserClient` would, a 401 triggers one
 * cookie refresh; the upload is then retried once, which is safe because a 401
 * means the backend never processed the request.
 */
export async function uploadPastPaper(
	fields: UploadPastPaperFields,
	fetchFn: typeof fetch = fetch
): Promise<UploadPastPaperResult> {
	const send = () =>
		fetchFn(UPLOAD_PATH, {
			method: 'POST',
			body: buildUploadForm(fields),
			credentials: 'same-origin',
			headers: { Accept: 'application/json' }
		});

	let response = await send();
	if (response.status === 401) {
		const refresh = await fetchFn(REFRESH_PATH, { method: 'POST', credentials: 'same-origin' });
		if (refresh.ok) response = await send();
	}

	const body = await readJson(response);
	if (response.ok && body) return { ok: true, paper: body as PastPaper };
	return { ok: false, response, error: body };
}

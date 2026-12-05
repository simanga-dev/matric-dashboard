import { describe, expect, it, vi } from 'vitest';
import {
	askPastPapers,
	searchPastPaperContent,
	uploadPastPaper,
	type UploadPastPaperFields
} from './past-papers';
import { createApiClient } from './client';
import type { PastPaper } from '$lib/types/past-papers';

const paper: PastPaper = {
	id: 'abc123',
	title: 'Mathematics P1 Nov 2025',
	subject: 'Mathematics',
	year: 2025,
	session: 'November',
	grade: 12,
	paperNumber: 1,
	kind: 'QuestionPaper',
	language: 'English',
	variant: null,
	fileType: 'pdf',
	sizeBytes: 9,
	memoId: null
};

function fields(overrides: Partial<UploadPastPaperFields> = {}): UploadPastPaperFields {
	return {
		file: new File(['%PDF-1.7'], 'Mathematics P1.pdf', { type: 'application/pdf' }),
		subject: 'Mathematics',
		year: 2025,
		session: 'November',
		...overrides
	};
}

function problem(status: number, body: Record<string, unknown>): Response {
	return new Response(JSON.stringify({ status, ...body }), {
		status,
		headers: { 'Content-Type': 'application/problem+json' }
	});
}

function sentForm(fetchFn: ReturnType<typeof vi.fn<typeof fetch>>, call = 0): FormData {
	const init = fetchFn.mock.calls[call]?.[1];
	expect(init?.body).toBeInstanceOf(FormData);
	return init?.body as FormData;
}

describe('uploadPastPaper', () => {
	it('posts multipart form fields named after the backend request', async () => {
		const fetchFn = vi.fn<typeof fetch>().mockResolvedValue(Response.json(paper, { status: 201 }));
		const input = fields({ fileName: '  Maths P1  ' });

		const result = await uploadPastPaper(input, fetchFn);

		expect(result).toEqual({ ok: true, paper });
		expect(fetchFn).toHaveBeenCalledOnce();
		const [url, init] = fetchFn.mock.calls[0]!;
		expect(url).toBe('/api/v1/past-papers');
		expect(init?.method).toBe('POST');
		expect(init?.credentials).toBe('same-origin');
		// The browser must set the multipart boundary itself.
		expect(new Headers(init?.headers).has('Content-Type')).toBe(false);

		const form = sentForm(fetchFn);
		const file = form.get('File');
		expect(file).toBeInstanceOf(File);
		expect((file as File).name).toBe('Mathematics P1.pdf');
		expect(form.get('Subject')).toBe('Mathematics');
		expect(form.get('Year')).toBe('2025');
		expect(form.get('Session')).toBe('November');
		expect(form.get('FileName')).toBe('Maths P1');
	});

	it('omits a blank display title so the backend uses the file name', async () => {
		const fetchFn = vi.fn<typeof fetch>().mockResolvedValue(Response.json(paper, { status: 201 }));

		await uploadPastPaper(fields({ fileName: '   ' }), fetchFn);

		expect(sentForm(fetchFn).has('FileName')).toBe(false);
	});

	it('returns validation problem details with the response', async () => {
		const body = { title: 'Validation failed', errors: { Subject: ['A subject is required.'] } };
		const fetchFn = vi.fn<typeof fetch>().mockResolvedValue(problem(400, body));

		const result = await uploadPastPaper(fields(), fetchFn);

		expect(result.ok).toBe(false);
		if (result.ok) return;
		expect(result.response.status).toBe(400);
		expect(result.error).toEqual({ status: 400, ...body });
	});

	it('returns a conflict as a failure carrying the problem detail', async () => {
		const fetchFn = vi
			.fn<typeof fetch>()
			.mockResolvedValue(
				problem(409, { detail: 'A past paper with this file name already exists.' })
			);

		const result = await uploadPastPaper(fields(), fetchFn);

		expect(result).toMatchObject({
			ok: false,
			error: { status: 409, detail: 'A past paper with this file name already exists.' }
		});
	});

	it('tolerates a non-JSON error body', async () => {
		const fetchFn = vi
			.fn<typeof fetch>()
			.mockResolvedValue(new Response('Payload Too Large', { status: 413 }));

		const result = await uploadPastPaper(fields(), fetchFn);

		expect(result.ok).toBe(false);
		if (result.ok) return;
		expect(result.response.status).toBe(413);
		expect(result.error).toBeUndefined();
	});

	it('refreshes the session once on 401 and retries the upload', async () => {
		const fetchFn = vi
			.fn<typeof fetch>()
			.mockResolvedValueOnce(new Response(null, { status: 401 }))
			.mockResolvedValueOnce(new Response(null, { status: 200 }))
			.mockResolvedValueOnce(Response.json(paper, { status: 201 }));

		const result = await uploadPastPaper(fields(), fetchFn);

		expect(result).toEqual({ ok: true, paper });
		expect(fetchFn).toHaveBeenCalledTimes(3);
		expect(fetchFn.mock.calls[1]?.[0]).toBe('/api/auth/refresh');
		expect(fetchFn.mock.calls[1]?.[1]?.method).toBe('POST');
		expect(sentForm(fetchFn, 2).get('Subject')).toBe('Mathematics');
	});

	it('returns the 401 without retrying when the refresh fails', async () => {
		const fetchFn = vi
			.fn<typeof fetch>()
			.mockResolvedValueOnce(new Response(null, { status: 401 }))
			.mockResolvedValueOnce(new Response(null, { status: 401 }));

		const result = await uploadPastPaper(fields(), fetchFn);

		expect(fetchFn).toHaveBeenCalledTimes(2);
		expect(result).toMatchObject({ ok: false, response: { status: 401 } });
	});
});

function jsonResponse(status: number, body: unknown): Response {
	return new Response(JSON.stringify(body), {
		status,
		headers: { 'Content-Type': status < 400 ? 'application/json' : 'application/problem+json' }
	});
}

function requestOf(fetchFn: ReturnType<typeof vi.fn<typeof fetch>>): Request {
	const input = fetchFn.mock.calls[0]?.[0];
	expect(input).toBeInstanceOf(Request);
	return input as Request;
}

describe('searchPastPaperContent', () => {
	it('sends the query and filters as search parameters', async () => {
		const list = {
			items: [{ paper, hits: [{ pageNumber: 3, snippet: 'a <<force>>' }], score: 1 }],
			totalCount: 1,
			pageNumber: 1,
			pageSize: 20,
			totalPages: 1,
			hasPreviousPage: false,
			hasNextPage: false
		};
		const fetchFn = vi.fn<typeof fetch>().mockResolvedValue(jsonResponse(200, list));
		const client = createApiClient(fetchFn, 'http://localhost');

		const result = await searchPastPaperContent({ q: 'force', year: 2024 }, client);

		const url = new URL(requestOf(fetchFn).url);
		expect(url.pathname).toBe('/api/v1/past-papers/search');
		expect(url.searchParams.get('q')).toBe('force');
		expect(url.searchParams.get('year')).toBe('2024');
		expect(result).toEqual(list);
	});

	it('throws when the search fails', async () => {
		const fetchFn = vi.fn<typeof fetch>().mockResolvedValue(jsonResponse(503, { status: 503 }));
		const client = createApiClient(fetchFn, 'http://localhost');
		await expect(searchPastPaperContent({ q: 'force' }, client)).rejects.toThrow();
	});
});

describe('askPastPapers', () => {
	it('posts the question and returns the answer', async () => {
		const answer = { answer: 'Use F = ma [1].', citations: [{ index: 1, paper, pageNumber: 4 }] };
		const fetchFn = vi.fn<typeof fetch>().mockResolvedValue(jsonResponse(200, answer));
		const client = createApiClient(fetchFn, 'http://localhost');

		const result = await askPastPapers(
			{ question: 'What is force?', subject: 'Physical Sciences' },
			client
		);

		const request = requestOf(fetchFn);
		expect(request.method).toBe('POST');
		expect(new URL(request.url).pathname).toBe('/api/v1/past-papers/ask');
		expect(await request.json()).toEqual({
			question: 'What is force?',
			subject: 'Physical Sciences'
		});
		expect(result).toEqual({ ok: true, answer });
	});

	it.each([
		[400, 'invalid'],
		[401, 'unauthorized'],
		[403, 'forbidden'],
		[429, 'rateLimited'],
		[503, 'unavailable'],
		[500, 'failed']
	] as const)('maps status %i to %s', async (status, reason) => {
		const fetchFn = vi.fn<typeof fetch>().mockResolvedValue(jsonResponse(status, { status }));
		const client = createApiClient(fetchFn, 'http://localhost');
		expect(await askPastPapers({ question: 'What is force?' }, client)).toEqual({
			ok: false,
			reason
		});
	});

	it('reports a network failure', async () => {
		const fetchFn = vi.fn<typeof fetch>().mockRejectedValue(new TypeError('Failed to fetch'));
		const client = createApiClient(fetchFn, 'http://localhost');
		expect(await askPastPapers({ question: 'What is force?' }, client)).toEqual({
			ok: false,
			reason: 'failed'
		});
	});
});

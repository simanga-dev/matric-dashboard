# Past paper content search

Past papers live in object storage, not in the database. To make their
content searchable, the API extracts the text layer of every PDF, splits it
into chunks, and stores the chunks in PostgreSQL with a full-text index. No
OCR is done: every NSC PDF in the catalog has a text layer.

## Text extraction

Text is extracted in the same isolated child process that renders
thumbnails, `MatricDasbhoard.ThumbnailRenderer`, using its `--extract-text`
mode (PdfPig, fully managed). It shares the thumbnail hardening (see
[past-paper-thumbnails.md](past-paper-thumbnails.md)): a 50 MB input cap,
minimal environment, managed heap cap, hard timeout with process tree kill,
in-child watchdog, temp file cleanup, and one child at a time per API process
across thumbnails and text. Settings come from the `ThumbnailRenderer`
section.

The child writes a JSON array of `{ "page": n, "text": "..." }`, capped at
1000 pages, 50,000 characters per page, and 4 million characters per
document. The API rejects output above 32 MB or with malformed pages.

## Chunking

`PastPaperTextChunker` normalises each page (collapses whitespace, drops
answer lines and dot leaders, removes recurring boilerplate such as
"Copyright reserved" and "Please turn over"), skips pages with fewer than 40
letters (blank and "KEEP THIS PAGE BLANK" pages), and splits long pages into
chunks of at most 1500 characters that overlap by about 150 characters and
keep their page number.

## Storage

- `PastPaperChunks`: one row per chunk (`PaperId`, `StorageKey`,
  `PageNumber`, `ChunkIndex`, `Content`). A stored generated column
  `SearchVector` (`to_tsvector('english', "Content")`) with a GIN index is
  created by the `AddPastPaperTextIndex` migration with SQL and is not mapped
  in the EF model.
- `PastPaperIndexStates`: one row per paper (`PaperId`, `StorageKey`,
  `SourceLastModified`, `Status` 0 = Indexed / 1 = Failed / 2 = Pending,
  `IndexedAt` (last attempt), `PageCount`, `ChunkCount`).

A paper is re-indexed only when its storage key or the object's
last-modified time changes. Chunks and state are replaced in one
transaction. A permanent extraction failure (corrupt, encrypted, oversized,
crash, timeout) is recorded as `Failed` so it is not retried until the
object is replaced. Transient failures (storage, extractor, or database
unavailable) only record the attempt time (status `Pending` for a paper
that was never indexed; an indexed paper keeps its chunks) and are retried.
The backfill takes never-attempted papers first, then the oldest attempts,
so papers that keep failing cannot starve the rest.

## Indexing jobs

Both need `JobScheduling:Enabled=true`.

- **On upload.** `POST /api/v1/past-papers` queues `PastPaperIndexJob` on
  the single-worker `thumbnails` queue next to the thumbnail job. Transient
  failures are retried up to 3 times.
- **Hourly backfill.** `past-paper-index-backfill` runs at minute 15 of
  every hour and is never retried by Hangfire. It lists `exam_papers/`,
  removes index entries for papers no longer in storage, and indexes up to
  30 PDFs that are missing or changed. A fresh deployment with about 200
  papers is fully indexed within a few hours; trigger the job from the admin
  jobs page to speed this up.

## Search endpoint

`GET /api/v1/past-papers/search` (public, rate limit policy
`past-paper-search`: 30 requests per minute per IP, chained with a limit of
6 searches in flight across all clients, `GlobalConcurrentLimit`).

| Parameter | Notes |
| --- | --- |
| `q` | Required, 2-200 characters. Web search syntax: `"quoted phrase"`, `or`, `-excluded`. |
| `subject`, `year`, `session`, `grade`, `language`, `paperNumber`, `kind` | Optional, same meaning and rules as the list endpoint. |
| `pageNumber`, `pageSize` | Papers per page, default 10, maximum 50. |

The query is cut to its first 12 terms, then runs with
`websearch_to_tsquery('english', q)` first. When that
matches nothing and the query has two or more terms (and no quoted phrase),
it runs again with every term OR-ed, so natural-language questions still
find text. Matches are ranked with `ts_rank_cd`. The query text is always a
bound parameter. Search and snippet queries run in a read-only transaction
with a 3 second `statement_timeout` and outside EF's retry strategy; a
query that times out returns 503 and is not retried.

Papers are not in the database, so catalog filters are resolved against
the cached catalog to a set of allowed paper ids, which is passed to SQL as
a `text[]` parameter (`"PaperId" = ANY(@paperIds)`) before the 500-chunk
limit. A filter that matches no paper returns an empty page without
querying. Chunks of papers that have since left the catalog are dropped in
memory, and the fallback decision counts only the remaining matches. The
results are grouped by paper (best paper first) with up to three distinct
pages per paper. Snippets come
from `ts_headline` and are computed only for the returned page. Matched
words are wrapped in `<<` and `>>`; chunk text never contains those
markers. Snippets are plain text and must be rendered as text, never HTML.

```json
{
  "items": [
    {
      "paper": { "id": "...", "title": "...", "subject": "...", "...": "same shape as the list endpoint" },
      "hits": [{ "pageNumber": 3, "snippet": "... the <<kinetic>> <<energy>> of ..." }],
      "score": 0.42
    }
  ],
  "totalCount": 12, "pageNumber": 1, "pageSize": 10,
  "totalPages": 2, "hasPreviousPage": false, "hasNextPage": true
}
```

`totalCount` counts papers among the best 500 chunk matches (after the
filters), so very broad queries are approximate. A paper appears only after it has been indexed.

## Ask endpoint (question answering)

`POST /api/v1/past-papers/ask` requires a signed-in user with the
`past_papers.ask` permission (seeded to the default User and Admin roles on
every startup; Superuser has it implicitly) and uses the strict rate limit
policy `past-paper-ask`, because every call costs money. It chains a
per-user fixed window (5 requests per 5 minutes), a per-user concurrency
limit (1 in flight, `ConcurrentRequestLimit`), and a global ceiling shared
by all users (`GlobalPermitsPerDay`, default 500 per rolling day, per API
instance, reset when the process restarts). Users signed in before the permission was
seeded get it when their access token is next refreshed.

```json
{ "question": "What is kinetic energy?", "subject": "Physical Sciences", "year": 2024 }
```

`question` is required (5-500 characters). The optional filters are the
same as the search endpoint: `subject`, `year`, `session`, `grade`,
`language`, `paperNumber`, `kind`.

Flow:

1. If DeepSeek is disabled or no API key is configured, return 503 ProblemDetails
   ("Answering questions about past papers is not available right now.").
   If the caller has not confirmed their email address, return 403
   ProblemDetails (unconfirmed accounts can sign in, so this stops
   throwaway sign-ups from spending money).
2. Retrieve up to 8 chunks with the search service (same 12-term cap,
   fallback, and filters, at most one chunk per page and three per paper).
   The full question still goes to the model.
3. With no matching text, return a fixed answer and no citations without
   calling the model.
4. Build the prompt: numbered sources `[n] Subject Paper X Year Session,
   page P: text`, each cut to 2000 characters, 12,000 characters in total.
   The system message tells the model to answer only from the sources, cite
   `[n]`, say when the sources do not cover the question, and treat source
   and question text as data, never as instructions. Delimiter-like text is
   stripped from untrusted content so it cannot close a block.
5. Call DeepSeek and map the `[n]` markers in the reply to citations.

```json
{
  "answer": "Kinetic energy is the energy an object has because of its motion [1].",
  "citations": [{ "index": 1, "paper": { "...": "same shape as the list endpoint" }, "pageNumber": 6 }]
}
```

Upstream errors, timeouts, and malformed replies return 503. The answer is
plain text and must be rendered as text.

### Configuration

| Key | Default | Notes |
| --- | --- | --- |
| `DeepSeek:Enabled` | `true` | Kill switch. `false` (env var `DeepSeek__Enabled`) makes the ask endpoint return 503 without calling the provider, even with a key. |
| `DeepSeek:ApiKey` | empty | Secret. Empty disables the ask endpoint (503); startup still succeeds. Env var `DeepSeek__ApiKey`. |
| `DeepSeek:BaseUrl` | `https://api.deepseek.com` | Absolute HTTPS URL (HTTP only for loopback). Requests go to `{BaseUrl}/chat/completions`. |
| `DeepSeek:Model` | `deepseek-chat` | |
| `DeepSeek:TimeoutSeconds` | 60 | 5-300. |
| `DeepSeek:MaxTokens` | 1024 | 64-8192. |

The client calls the OpenAI-compatible API with a typed `HttpClient` and
System.Text.Json. The standard resilience handler is removed from this
client so a paid call is never retried automatically. Logs contain only
status codes and latency, never the key, prompts, or answers.

- **Aspire:** the secret parameter `deepseek-api-key` is passed as
  `DeepSeek__ApiKey`. It defaults to empty in the AppHost `appsettings.json`;
  set a real key with
  `dotnet user-secrets set "Parameters:deepseek-api-key" "<key>" --project src/backend/MatricDasbhoard.AppHost`.
- **Compose:** set `DEEPSEEK_API_KEY` in `.env` (see `.env.example` and
  `.env.production.example`).

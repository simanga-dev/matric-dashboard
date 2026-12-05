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
  `SourceLastModified`, `Status` 0 = Indexed / 1 = Failed, `IndexedAt`,
  `PageCount`, `ChunkCount`).

A paper is re-indexed only when its storage key or the object's
last-modified time changes. Chunks and state are replaced in one
transaction. A permanent extraction failure (corrupt, encrypted, oversized,
crash, timeout) is recorded as `Failed` so it is not retried until the
object is replaced; transient failures (storage, extractor, or database
unavailable) record nothing and are retried.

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
